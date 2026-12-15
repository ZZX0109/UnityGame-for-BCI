using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.G2.Tests
{
    public class MappingReviewTests
    {
        Retarget map;
        [SetUp] public void SetUp(){map=new Retarget(Mechanism.Load());}

        // Construct a known local hinge without relying on the runtime angle extractor.
        static void Bend(Sample s,int finger,float mcp,float pip,float lateral)
        {
            var axis=Quaternion.AngleAxis(mcp,Vector3.left);
            var toward=axis*Vector3.up;
            var right=Vector3.right;
            var a=toward*Mathf.Cos(lateral)+right*Mathf.Sin(lateral);
            var hinge=toward*Mathf.Sin(lateral)-right*Mathf.Cos(lateral);
            var b=Quaternion.AngleAxis(pip,hinge)*a;
            int k=7+5*finger;
            s.points[k+1]=s.points[k]+a*.043f;
            s.points[k+2]=s.points[k+1]+b*.025f;
            s.points[k+3]=s.points[k+2]+b*.018f;
        }

        [TestCase(false,0f)]
        [TestCase(true,.17f)]
        public void DeepFlexionReturnAndRecovery(bool rotate,float lateral)
        {
            int i=0;
            foreach(int mcp in new[]{88,89,90,91,92,91,90,89,88})
            {
                var s=Inputs.Human(i,i*.025,.75f);
                for(int d=0;d<4;d++)Bend(s,d,mcp,60,lateral);
                if(rotate)for(int k=0;k<26;k++)
                    s.points[k]=Quaternion.Euler(39,-71,28)*s.points[k]+Vector3.one;
                var y=map.Map(s,s.time,false);
                Assert.True(y.valid,y.reason);
                for(int k=6;k<=9;k++)
                {
                    Assert.AreEqual(60,map.raw[k]*Mathf.Rad2Deg,.01f);
                    Assert.AreEqual(60,y.q[k]*Mathf.Rad2Deg,.01f);
                }
                TestContext.WriteLine($"MCP {mcp}, PIP {map.raw[9]*Mathf.Rad2Deg:F3}");
                i++;
            }
            var lost=Inputs.Human(i,i*.025,.75f);
            lost.valid[10]=false;
            Assert.False(map.Map(lost,lost.time,false).valid);
            var recovered=Inputs.Human(i+1,(i+1)*.025,.75f);
            Bend(recovered,0,91,-15,lateral);
            var outFrame=map.Map(recovered,recovered.time,false);
            Assert.True(outFrame.valid);
            Assert.AreEqual(-15,map.raw[9]*Mathf.Rad2Deg,.01f);
            Assert.AreEqual(0,outFrame.q[9],1e-5f);
            var malformed=Inputs.Human(i+2,(i+2)*.025,.75f);
            malformed.points[8]=malformed.points[7]+Vector3.right*.043f;
            Assert.IsNull(map.Map(malformed,malformed.time,false).q);
        }

        [Test] public void DeepFlexionOptimizedBound()
        {
            float[] prior=null;
            int i=0;
            foreach(int mcp in new[]{88,89,90,91,92,91,90,89,88})
            {
                var s=Inputs.Human(i,i*.025,.75f);
                Bend(s,0,mcp,60,0);
                var y=map.Map(s,s.time,true);
                Assert.IsTrue(y.valid);
                Assert.AreEqual("B",y.algorithm);
                Assert.AreEqual(60,map.raw[9]*Mathf.Rad2Deg,.01f);
                if(prior!=null)
                    foreach(int d in new[]{4,5,9,10,11,12})Assert.LessOrEqual(Mathf.Abs(y.q[d]-prior[d]),.15001f);
                prior=y.q;i++;
            }
        }

        void Stage(int index, int start, bool unstable=false)
        {
            for(int k=0;k<8;k++)
            {
                int n=start+k;
                var s=Inputs.Human(n,n*.025,0,0);
                int pose=unstable?k%2:index;
                for(int d=0;d<4;d++)
                    Bend(s,d,pose==1?27:pose==2?65:0,pose==1?31:pose==2?70:0,pose==3?.16f:0);
                if(pose==4)s.points[5]=s.points[10]+Vector3.right*.016f;
                Assert.True(map.Map(s,s.time,true).valid);
            }
        }

        [Test] public void SingleFrameCannotChangeAperture()
        {
            var v=Inputs.Clip(0);var y=map.Map(v,0,true);
            Assert.False(map.TryCapture(0,out _));
            Assert.False(map.TryCapture(4,out _));
            Assert.False(map.cal.Capture(0,map.raw,y.ratio));
            Assert.False(map.cal.Capture(4,map.raw,y.ratio));
            map.Reset();
            var result=map.Map(Inputs.Clip(0),0,true);
            Assert.AreEqual(y.desired,result.desired,1e-6);
            Assert.Greater(result.desired,.06f);
        }

        [Test] public void StableOrderedWindowsAndTransactionalLoad()
        {
            Stage(0,0,true);
            Assert.False(map.TryCapture(0,out _));
            Stage(0,8);
            Assert.IsTrue(map.TryCapture(0,out var info),info);
            Assert.False(map.TryCapture(0,out _));
            Assert.False(map.TryCapture(1,out _));
            Assert.False(map.TryCapture(4,out _));
            for(int i=1;i<5;i++)
            {
                Stage(i,8+i*8);
                Assert.AreEqual("bench-v1",map.cal.version);
                Assert.True(map.TryCapture(i,out var detail),detail);
            }
            var good=map.cal.Copy();
            var json=JsonUtility.ToJson(good);
            Assert.AreEqual("bench-v2",good.version);
            Assert.True(map.TryLoad(JsonUtility.FromJson<Calibration>(json),"Points",out var loaded),loaded);
            // Unity JSON may round a double timestamp by one ULP. Check each
            // parsed time, then require byte-exact retention of the loaded profile.
            var loadedProfile=map.cal;
            var loadedJson=JsonUtility.ToJson(loadedProfile);
            for(int i=0;i<5;i++)
            {
                Assert.AreEqual(good.firstTime[i],loadedProfile.firstTime[i],1e-15);
                Assert.AreEqual(good.lastTime[i],loadedProfile.lastTime[i],1e-15);
            }
            CollectionAssert.AreEqual(good.neutral,loadedProfile.neutral);
            CollectionAssert.AreEqual(good.half,loadedProfile.half);
            CollectionAssert.AreEqual(good.flex,loadedProfile.flex);
            CollectionAssert.AreEqual(good.splay,loadedProfile.splay);
            CollectionAssert.AreEqual(good.opposed,loadedProfile.opposed);
            Directory.CreateDirectory("Results/InspireG2");
            File.WriteAllText("Results/InspireG2/profile-stable.json",json);
            Assert.False(map.TryLoad(good,"OpenXR",out _));
            var contact=good.Copy();
            contact.inputSource="Contact";contact.sampleSource="SYNTHETIC_CONTACT";
            Assert.True(contact.Validate("SYNTHETIC_CONTACT",out _));
            Assert.False(contact.Validate("CONTACT_IMPORT",out _));
            Action<Calibration>[] invalid={
                c=>c.closed=c.open, c=>c.closed=c.open+.1f, c=>c.closed=c.open-.01f,
                c=>c.open=float.NaN,c=>c.flex[1]=float.PositiveInfinity,c=>c.splay=null,
                c=>c.half=new float[12],c=>c.half[0]=c.flex[0]+.1f,c=>c.inputSource="Contact",
                c=>c.version="other",c=>c.firstFrame[1]=c.lastFrame[0],
                c=>c.angleSd[4]=.06f,c=>c.ratioSd[1]=float.NaN,c=>c.lastTime[1]=c.firstTime[1]
            };
            foreach(var change in invalid)
            {
                var corrupt=good.Copy();change(corrupt);
                Assert.False(map.TryLoad(corrupt,"Points",out _));
                Assert.AreSame(loadedProfile,map.cal);
                Assert.AreEqual(loadedJson,JsonUtility.ToJson(map.cal));
            }
            var active=map.cal;
            map.cal=good.Copy();map.cal.closed=map.cal.open;
            Assert.IsNull(map.Map(Inputs.Human(51,1.275,0),1.275,true).q);
            map.cal=active;
            Assert.True(map.Map(Inputs.Human(52,1.30,0),1.30,true).valid);
        }
    }
}
