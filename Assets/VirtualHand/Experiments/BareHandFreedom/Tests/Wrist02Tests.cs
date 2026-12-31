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
        [Test]
        public void DailySharesBothReleasedElenaArmsWithTheDualArmLab()
        {
            const string folder="Assets/VirtualHand/Experiments/BareHandFreedom/";
            Scene Load(string name,out bool opened)
            {
                string path=folder+name+".unity";
                var scene=SceneManager.GetSceneByPath(path);
                opened=!scene.isLoaded;
                return opened ? EditorSceneManager.OpenScene(path,OpenSceneMode.Additive) : scene;
            }
            var source=Load("BareHandDualArmsLab",out bool closeSource);
            try
            {
                var daily=Load("DailyTaskLab",out bool closeDaily);
                try
                {
                    BareHandDualArmRig Find(Scene scene)=>scene.GetRootGameObjects()
                        .SelectMany(g=>g.GetComponentsInChildren<BareHandDualArmRig>(true)).Single();
                    void SameSkin(SkinnedMeshRenderer expected,SkinnedMeshRenderer actual)
                    {
                        Assert.NotNull(expected.sharedMesh);
                        Assert.AreSame(expected.sharedMesh,actual.sharedMesh);
                        CollectionAssert.AreEqual(expected.sharedMaterials,actual.sharedMaterials);
                        Assert.AreEqual(expected.quality,actual.quality);
                        CollectionAssert.AreEqual(expected.bones.Select(b=>b?b.name:null),
                                                  actual.bones.Select(b=>b?b.name:null));
                    }
                    var a=Find(source);
                    var b=Find(daily);
                    Assert.False(b.ShortWrist);
                    var original=a.GetComponentInChildren<UpperLimbForearmSkinTwist>(true);
                    var current=b.GetComponentInChildren<UpperLimbForearmSkinTwist>(true);
                    SameSkin(original.proximalSkin,current.proximalSkin);
                    SameSkin(original.leftForearmSkin,current.leftForearmSkin);
                    SameSkin(original.rightForearmSkin,current.rightForearmSkin);
                    var body=a.GetComponent<FullBodyPoseController>();
                    var other=b.GetComponent<FullBodyPoseController>();
                    SkinnedMeshRenderer Palm(Transform wrist)=>wrist.GetComponentInChildren<HandRigDriver>(true)
                        .GetComponentInChildren<SkinnedMeshRenderer>(true);
                    SameSkin(Palm(body.leftWrist),Palm(other.leftWrist));
                    SameSkin(Palm(body.rightWrist),Palm(other.rightWrist));
                }
                finally { if(closeDaily)EditorSceneManager.CloseScene(daily,true); }
            }
            finally { if(closeSource)EditorSceneManager.CloseScene(source,true); }
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void ElbowSwivelPreservesReachAndRespectsFiniteTable(int side)
        {
            var top=new DailySurfaces.Surface
            {
                center=new Vector3(0,-.377f,.395f), half=new Vector3(.43f,.022f,.26f),
                inverse=Quaternion.identity,rotation=Quaternion.identity,table=true
            };
            var s=new Vector3(.18f*side,-.24f,-.085f);
            var w=new Vector3(.16f*side,-.26f,.31f);
            var e=new Vector3(.216f*side,-.371f,.112f);
            Vector3 lateral=Vector3.right*side;
            Assert.True(DailySurfaces.ClearArm(top,s,e,w,lateral,out var next));
            Assert.Greater(next.y,e.y);
            Assert.Greater(side*next.x,side*e.x);
            Assert.AreEqual((s-e).magnitude,(s-next).magnitude,.000001f);
            Assert.AreEqual((w-e).magnitude,(w-next).magnitude,.000001f);
            Assert.False(DailySurfaces.ClearArm(top,s,next,w,lateral,out _));
            var outside=Vector3.right*side;
            Assert.False(DailySurfaces.ClearArm(top,s+outside,e+outside,w+outside,lateral,out _));
            Assert.False(DailySurfaces.ClearArm(top,s,(s+w)*.5f,w,lateral,out _));
            var rot=Quaternion.Euler(12,31,-19);
            top.center=rot*top.center;
            top.rotation=rot;
            top.inverse=Quaternion.Inverse(rot);
            Assert.True(DailySurfaces.ClearArm(top,rot*s,rot*e,rot*w,rot*lateral,out var rotated));
            Assert.Less(Vector3.Distance(rot*next,rotated),.000001f);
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
                bool Apply()=>WristCalibration.Fit(m,Vector3.zero,Vector3.forward,Vector3.right,s);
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

        static WristCalibration.Size Input(float mm)=>new WristCalibration.Size
            {mm=mm,origin=WristCalibration.Origin.Preset,quality=1};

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

        [Test]
        public void PartialImportCannotEnableCalibration()
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, @"{""version"":1,""unit"":""mm"",""left"":{""confirm40mm"":true}}");
                Assert.False(WristCalibration.TryLoad(path, out var invalid));
                Assert.IsNull(invalid);
                var c = new WristCalibration();
                c.left.wristWidth = Input(50);
                c.right.wristThickness = Input(36);
                var frozen = c.Snapshot();
                c.left.wristWidth.mm = 68;
                Assert.AreEqual(50, frozen.left.wristWidth.mm);
                Assert.AreEqual(36, frozen.right.wristThickness.mm);
                c.left.fingers = new WristCalibration.Size[3];
                Assert.False(c.Valid());
            }
            finally { File.Delete(path); }
        }

        static Vector2 Section(Mesh mesh, Vector3 origin, Vector3 axis, Vector3 x, Vector3 y,float at=.04f)
        {
            var triangles=mesh.triangles;
            var p=mesh.vertices;
            Vector2 hi=Vector2.negativeInfinity,lo=Vector2.positiveInfinity;
            for(int i=0;i<triangles.Length;i++)
            {
                var a=p[triangles[i]]-origin;
                var b=p[triangles[i%3==2?i-2:i+1]]-origin;
                float da=Vector3.Dot(a,axis),db=Vector3.Dot(b,axis);
                if((da<at)==(db<at))continue;
                var v=Vector3.Lerp(a,b,Mathf.InverseLerp(da,db,at));
                var q=new Vector2(Vector3.Dot(v,x),Vector3.Dot(v,y));
                lo=Vector2.Min(lo,q);hi=Vector2.Max(hi,q);
            }
            return 1000*(hi-lo);
        }

        [UnityTest]
        public IEnumerator CuffUsesTheReleasedWristWithoutChangingItsRimOrWeights()
        {
            yield return new EnterPlayMode();
            EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var rig=Object.FindObjectOfType<BareHandDualArmRig>();
            var body=rig.GetComponent<FullBodyPoseController>();
            var twist=rig.GetComponentInChildren<UpperLimbForearmSkinTwist>();
            foreach(bool left in new[]{true,false})
            {
                var src=(left?twist.leftForearmSkin:twist.rightForearmSkin).sharedMesh;
                var mesh=Object.Instantiate(src);
                mesh.name=src.name;
                try
                {
                    var elbow=left?body.leftElbow:body.rightElbow;
                    var wrist=left?body.leftWrist:body.rightWrist;
                    var bones=wrist.GetComponentsInChildren<Transform>(true);
                    var across=BareHandSkin.FindBone(bones,XRHandJointID.LittleProximal).position -
                        BareHandSkin.FindBone(bones,XRHandJointID.IndexProximal).position;
                    var from=mesh.bindposes[0].inverse;
                    var root=from.MultiplyPoint3x4(elbow.InverseTransformPoint(wrist.position));
                    var axis=(from.MultiplyPoint3x4(Vector3.zero)-root).normalized;
                    var y=Vector3.Cross(axis,from.MultiplyVector(elbow.InverseTransformVector(across))).normalized;
                    var x=Vector3.Cross(y,axis);
                    WristEnd.Build(mesh,root,axis);
                    var old=mesh.vertices;
                    var tags=mesh.uv3;
                    var tri=mesh.triangles;
                    var before=Section(mesh,root,axis,x,y);
                    WristEnd.FitUncalibrated(mesh,elbow,wrist,across);
                    var after=Section(mesh,root,axis,x,y);
                    var p=mesh.vertices;
                    Debug.Log($"[Cuff] left={left} section40mm={before:F3} -> {after:F3} vertices={p.Length}");
                    Assert.Greater(before.x,40);Assert.Greater(before.y,30);
                    Assert.That(after.x/before.x,Is.InRange(.84f,.95f));
                    Assert.That(after.y/before.y,Is.InRange(.68f,.82f));
                    Assert.Greater(after.x,after.y);
                    CollectionAssert.AreEqual(src.boneWeights,mesh.boneWeights);
                    CollectionAssert.AreEqual(src.bindposes,mesh.bindposes);
                    CollectionAssert.AreEqual(tags,mesh.uv3);
                    CollectionAssert.AreEqual(tri,mesh.triangles);
                    Assert.Greater(tags.Count(v=>v==Vector2.up),24);
                    Assert.AreEqual(40,tags.Count(v=>v==Vector2.right));
                    for(int i=0;i<p.Length;i++)
                    {
                        if(tags[i]==Vector2.up)Assert.AreEqual(old[i],p[i]);
                        float d=Vector3.Dot(old[i]-root,axis);
                        float pos=Vector3.Dot(p[i]-root,axis);
                        if(d<=.034f)Assert.AreEqual(d,pos,.000001f);
                        if(tags[i]==Vector2.right)Assert.AreEqual(.051f,pos,.00001f);
                    }
                    for(int i=0;i<tri.Length;i+=3)
                    {
                        int a=tri[i], b=tri[i+1], c=tri[i+2];
                        var normal=Vector3.Cross(old[b]-old[a],old[c]-old[a]);
                        if(normal.sqrMagnitude>1e-16f)
                            Assert.Greater(Vector3.Dot(normal,Vector3.Cross(p[b]-p[a],p[c]-p[a])),0f,
                                "Collapsed or inverted face "+(i/3));
                    }
                }
                finally { Object.DestroyImmediate(mesh); }
            }
            yield return new ExitPlayMode();
        }

        static void CheckFaces(Mesh mesh, Vector3[] old)
        {
            var points=mesh.vertices;
            var tri=mesh.triangles;
            for(int k=0;k<tri.Length;k+=3)
            {
                int a=tri[k],b=tri[k+1],c=tri[k+2];
                var n=Vector3.Cross(old[b]-old[a],old[c]-old[a]);
                if(n.sqrMagnitude>1e-16f && Vector3.Dot(n,Vector3.Cross(points[b]-points[a],points[c]-points[a]))<=0)
                    Assert.Fail("Folded wrist or palm face "+k/3);
            }
        }

        [UnityTest]
        public IEnumerator ContourNarrowsTheHeelAndPreservesTheDistalSkin()
        {
            yield return new EnterPlayMode();
            EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var rig=Object.FindObjectOfType<BareHandDualArmRig>();
            var body=rig.GetComponent<FullBodyPoseController>();
            var twist=rig.GetComponentInChildren<UpperLimbForearmSkinTwist>();
            foreach(bool left in new[]{true,false})
            {
                var elbow=left?body.leftElbow:body.rightElbow;
                var wrist=left?body.leftWrist:body.rightWrist;
                var arm=left?twist.leftForearmSkin:twist.rightForearmSkin;
                var hand=wrist.GetComponentInChildren<HandRigDriver>(true).GetComponentInChildren<SkinnedMeshRenderer>(true);
                var cuff=Object.Instantiate(arm.sharedMesh);
                var palm=Object.Instantiate(hand.sharedMesh);
                cuff.name=arm.sharedMesh.name;
                palm.name=hand.sharedMesh.name;
                try
                {
                    var bones=wrist.GetComponentsInChildren<Transform>(true);
                    var across=BareHandSkin.FindBone(bones,XRHandJointID.LittleProximal).position -
                        BareHandSkin.FindBone(bones,XRHandJointID.IndexProximal).position;
                    var from=cuff.bindposes[0].inverse;
                    var origin=from.MultiplyPoint3x4(elbow.InverseTransformPoint(wrist.position));
                    var axis=(from.MultiplyPoint3x4(Vector3.zero)-origin).normalized;
                    var y=Vector3.Cross(axis,from.MultiplyVector(elbow.InverseTransformVector(across))).normalized;
                    var x=Vector3.Cross(y,axis);
                    int index=System.Array.IndexOf(hand.bones,arm.bones[0]);
                    Assert.GreaterOrEqual(index,0);
                    var toArm=from*palm.bindposes[index];
                    WristEnd.Build(cuff,origin,axis);
                    var oldArm=cuff.vertices;
                    var oldHand=palm.vertices;
                    var oldRoot=Section(cuff,origin,axis,x,y,0);
                    WristEnd.Taper(cuff,palm,index,elbow,wrist,across);
                    CheckFaces(cuff,oldArm);
                    CheckFaces(palm,oldHand);
                    var next=palm.vertices;
                    int changed=0;
                    for(int i=0;i<next.Length;i++)
                    {
                        if(oldHand[i].Equals(next[i]))continue;
                        changed++;
                        if(Vector3.Dot(toArm.MultiplyPoint3x4(oldHand[i])-origin,axis)<=-.027f)
                            Assert.Fail("Changed a vertex outside the palm heel");
                    }
                    Assert.Greater(changed,100);
                    CollectionAssert.AreEqual(arm.sharedMesh.boneWeights,cuff.boneWeights);
                    CollectionAssert.AreEqual(hand.sharedMesh.boneWeights,palm.boneWeights);
                    CollectionAssert.AreEqual(hand.sharedMesh.bindposes,palm.bindposes);
                    CollectionAssert.AreEqual(arm.sharedMesh.bindposes,cuff.bindposes);
                    var last=oldRoot;
                    foreach(int mm in new[]{0,5,10,15,20,25,30,35,40})
                    {
                        var section=Section(cuff,origin,axis,x,y,mm*.001f);
                        Debug.Log($"[WristContour] left={left} mm={mm} size={section:F3} palmVerticesChanged={changed}");
                        Assert.That(section.x,Is.InRange(32f,62f));
                        Assert.That(section.y,Is.InRange(21f,38f));
                        if(mm==0)
                        {
                            Assert.Less(section.x,55f,"Wrist root is still too wide.");
                            Assert.Less(section.y,33f,"Wrist root is still too thick.");
                        }
                        Assert.Less(section.x,last.x);
                        Assert.Less(section.y,last.y);
                        last=section;
                    }
                }
                finally { Object.DestroyImmediate(cuff);Object.DestroyImmediate(palm); }
            }
            yield return new ExitPlayMode();
        }

        // The actual Elena runtime skin must retain bind poses, weights and both boundaries.
        [UnityTest]
        public IEnumerator ReleasedRigAppliesMeasuredSideOnly()
        {
            yield return new EnterPlayMode();
            EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var rig = Object.FindObjectOfType<BareHandDualArmRig>();
            Assert.IsNotNull(rig);
            var body = rig.GetComponent<FullBodyPoseController>();
            var twist = rig.GetComponentInChildren<UpperLimbForearmSkinTwist>();
            foreach (bool left in new[]{true,false})
            {
                var skin = (left ? twist.leftForearmSkin : twist.rightForearmSkin).sharedMesh;
                var opposite = (left ? twist.rightForearmSkin : twist.leftForearmSkin).sharedMesh;
                Assert.AreNotSame(skin, opposite);
                var w = left ? body.leftWrist : body.rightWrist;
                var e = left ? body.leftElbow : body.rightElbow;
                var transforms = w.GetComponentsInChildren<Transform>(true);
                var across = BareHandSkin.FindBone(transforms, XRHandJointID.LittleProximal).position -
                             BareHandSkin.FindBone(transforms, XRHandJointID.IndexProximal).position;
                var c = new WristCalibration();
                var side = left ? c.left : c.right;
                side.wristWidth = new WristCalibration.Size { origin=WristCalibration.Origin.Measured, mm=left ? 48 : 62, quality=1 };
                side.wristThickness = new WristCalibration.Size { origin=WristCalibration.Origin.Measured, mm=left ? 31 : 43, quality=1 };
                var original = skin.vertices;
                var untouched = opposite.vertices;
                var binds = skin.bindposes;
                var weights = skin.boneWeights;
                var tags = skin.uv3;
                Assert.False(c.Apply(skin, e, w, across, left));
                CollectionAssert.AreEqual(original, skin.vertices);
                side.confirm40mm = true;
                Assert.False(c.Apply(skin, e, w, across, !left));
                Assert.True(c.Apply(skin, e, w, across, left));
                var changed = skin.vertices;
                var affected = 0;
                for (int i = 0; i < original.Length; i++)
                {
                    if (tags[i] == Vector2.right || tags[i] == Vector2.up)
                        Assert.AreEqual(original[i], changed[i]);
                    if ((original[i]-changed[i]).sqrMagnitude > 1e-12f) affected++;
                }
                Assert.Greater(affected, 0);
                Assert.True(c.Apply(skin, e, w, across, left));
                CollectionAssert.AreEqual(changed, skin.vertices);
                CollectionAssert.AreEqual(untouched, opposite.vertices);
                CollectionAssert.AreEqual(binds, skin.bindposes);
                CollectionAssert.AreEqual(weights, skin.boneWeights);
            }
            yield return new ExitPlayMode();
        }
    }
}
