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
