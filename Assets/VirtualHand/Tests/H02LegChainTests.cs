#if UNITY_EDITOR
using System;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.LowerLimb.H02.Tests
{
    public sealed class H02LegChainTests
    {
        Transform root;
        LegChain[] legs;

        [SetUp]
        public void Build()
        {
            root=new GameObject("H02 articulation fixture").transform;
            LegChain BuildSide(int sign)
            {
                string suffix=sign<0?"_l":"_r";
                Transform Add(string name,Transform parent,Vector3 translation)
                {
                    var joint=new GameObject(name+suffix).transform;
                    joint.SetParent(parent,false);
                    joint.localPosition=translation;
                    return joint;
                }
                var hip=Add("thigh",root,new Vector3(sign*.09f,.9f,0));
                var knee=Add("calf",hip,new Vector3(0,-.44f,.03f));
                var ankle=Add("foot",knee,new Vector3(0,-.39f,-.03f));
                Add("ball",ankle,new Vector3(0,-.05f,.12f));
                return new LegChain(hip.GetComponentsInChildren<Transform>(),sign);
            }
            legs=new[]{BuildSide(-1),BuildSide(1)};
        }

        [TearDown]
        public void Cleanup()=>UnityEngine.Object.DestroyImmediate(root.gameObject);

        [TestCase(0),TestCase(1),TestCase(2),TestCase(3),TestCase(4),TestCase(5),TestCase(6)]
        public void BothSidesClampOnlyOutsideInclusiveBounds(int axis)
        {
            float min=LegChain.Min[axis],max=LegChain.Max[axis];
            foreach(var leg in legs)
            foreach(float value in new[]{min-1,min,min+.01f,0,max-.01f,max,max+1,max})
            {
                leg.angles[axis]=value;
                leg.Forward();
                bool limited=value<min||value>max;
                Assert.IsTrue(leg.hasFkSample);
                Assert.AreEqual(value,leg.requested[axis]);
                Assert.AreEqual(Mathf.Clamp(value,min,max),leg.angles[axis]);
                Assert.AreEqual(limited,leg.limited);
                Assert.AreEqual(limited?1<<axis:0,leg.limitMask);
                Assert.AreEqual(0,leg.error);
                Assert.AreEqual(leg.upper,Vector3.Distance(leg.hip.position,leg.knee.position),1e-5f);
                Assert.AreEqual(leg.lower,Vector3.Distance(leg.knee.position,leg.ankle.position),1e-5f);
            }
        }

        [Test]
        public void MirrorSignsAndJointOrderMatchStandingFrame()
        {
            foreach(var leg in legs)
            {
                var cmd=new LimbCommand{flex=47,abduct=21,external=12,knee=62,dorsiflex=17,invert=8,forefoot=26};
                var axis=leg.RestAxis;
                cmd.Write(leg.angles);leg.Forward();
                int sign=leg.sign;
                Quaternion thigh=Quaternion.AngleAxis(sign*21,Vector3.forward)*
                    Quaternion.AngleAxis(-47,Vector3.right)*Quaternion.AngleAxis(sign*12,axis);
                Quaternion calf=thigh*Quaternion.AngleAxis(62,Vector3.right);
                Quaternion ankle=calf*Quaternion.AngleAxis(-17,Vector3.right)*
                    Quaternion.AngleAxis(-sign*8,Vector3.forward);
                Assert.Less(Quaternion.Angle(thigh,leg.ThighFrame),.1f);
                Assert.Less(Quaternion.Angle(calf,leg.CalfFrame),.1f);
                Assert.Less(Quaternion.Angle(ankle,leg.FootFrame),.1f);
                Assert.Less(Quaternion.Angle(ankle*Quaternion.AngleAxis(-26,Vector3.right),leg.toe.rotation),.1f);
            }
            Assert.AreEqual(-legs[0].ankle.position.x,legs[1].ankle.position.x,1e-5f);
            Assert.AreEqual(legs[0].ankle.position.y,legs[1].ankle.position.y,1e-5f);
            Assert.AreEqual(legs[0].ankle.position.z,legs[1].ankle.position.z,1e-5f);
        }

        [Test]
        public void BothThighAndKneeViolationsSurviveAValidLastChannel()
        {
            var left=legs[0];var right=legs[1];
            left.angles[0]=-90;left.angles[3]=200;left.angles[5]=34;
            right.angles[2]=90;right.angles[3]=28.5f;
            left.Forward();right.Forward();
            Assert.AreEqual(41,left.limitMask);Assert.AreEqual(4,right.limitMask);
            Assert.AreEqual(130,Quaternion.Angle(left.ThighFrame,left.CalfFrame),.05f);
            Assert.AreEqual(28.5f,Quaternion.Angle(right.ThighFrame,right.CalfFrame),.05f);
            Assert.IsTrue(left.limited&&right.limited);
            var columns=LowerLimbLab.StudyHeader.Split(',').Skip(9).ToArray();
            var values=LowerLimbLab.StudyLegFields(left,right).Split(',');
            Assert.AreEqual(columns.Length,values.Length);
            string Read(string name)=>values[Array.IndexOf(columns,name)];
            Assert.AreEqual("True",Read("limited"));
            Assert.AreEqual("True",Read("limitedR"));
            Assert.AreEqual("FK",Read("solver"));
            Assert.AreEqual("200",Read("kneeRequestedL_deg"));
            Assert.AreEqual("130",Read("kneeAppliedL_deg"));
            Assert.AreEqual("28.5",Read("kneeAppliedR_deg"));
            Assert.AreEqual(left.KneeFlexion,float.Parse(Read("knee_deg"),CultureInfo.InvariantCulture),.001f);
            left.Reset();
            Assert.IsFalse(left.hasFkSample||left.limited);
            Assert.IsTrue(left.angles.All(x=>x==0)&&left.requested.All(x=>x==0));
            Assert.IsTrue(right.limited);
        }

        [Test]
        public void InverseReachAndForwardLimitsHaveIndependentLifetimes()
        {
            foreach(var leg in legs)
            {
                leg.angles[3]=200;leg.Forward();
                Assert.IsTrue(leg.limited);
                var target=leg.restAnkle+new Vector3(.02f*leg.sign,.17f,.14f);
                leg.Inverse(target);
                Assert.IsFalse(leg.hasFkSample||leg.limited);
                Assert.AreEqual(0,leg.limitMask);
                Assert.Less(leg.error,.001f);
                Assert.Less(Vector3.Distance(target,leg.ankle.position),.001f);
                leg.Inverse(target+Vector3.forward*2);
                Assert.IsTrue(leg.limited);
                Assert.Greater(leg.error,.1f);
            }
            string[] values=LowerLimbLab.StudyLegFields(legs[0],legs[1]).Split(',');
            Assert.AreEqual("IK",values[2]);
            Assert.IsTrue(values.Skip(3).Take(6).All(string.IsNullOrEmpty));
            foreach(var leg in legs)
            {
                leg.angles[3]=100;leg.Forward();
                Assert.AreEqual(0,leg.error);
                Assert.IsFalse(leg.limited);
            }
        }

        [Test]
        public void InvalidDirectFkDoesNotPoisonTransforms()
        {
            var leg=legs[0];
            leg.angles[3]=float.NaN;leg.angles[4]=float.PositiveInfinity;
            leg.Forward();
            Assert.IsTrue(leg.limited);
            Assert.AreEqual(24,leg.limitMask);
            Assert.AreEqual(0,leg.angles[3]);
            Assert.IsTrue(float.IsNaN(leg.requested[3]));
            Assert.IsTrue(float.IsFinite(leg.ankle.position.sqrMagnitude));
            Assert.IsFalse(new LimbCommand{abduct=float.NaN}.Valid);
        }

        [Test]
        public void ReproducibleBodySamplesAndRunwayAnchors()
        {
            Assert.AreEqual(14,H02Motion.Count);
            Assert.AreEqual(14,Enumerable.Range(0,14).Select(H02Motion.Name).Distinct().Count());
            for(int motion=0;motion<H02Motion.Count;motion++)
            for(int f=0;f<=60;f++)
            {
                var pose=H02Motion.Sample(motion,f/60f);
                var mirrored=H02Motion.Sample(motion,f/60f,true);
                Assert.IsTrue(pose.command.left.Valid&&pose.command.right.Valid);
                Assert.AreEqual(mirrored.command.right,pose.command.left);
                Assert.IsTrue(pose.lockLeft||pose.lockRight);
                if(!pose.ik)continue;
                if(f<30)Assert.AreEqual(.18f,pose.leftOffset.z+pose.travel,1e-6f);
                if(f>=30)Assert.AreEqual(.54f,pose.rightOffset.z+pose.travel,1e-6f);
            }
        }
    }
}
#endif
