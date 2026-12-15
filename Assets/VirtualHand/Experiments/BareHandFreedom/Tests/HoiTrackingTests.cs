using NUnit.Framework;
using UnityEngine;
using UnityEngine.XR.Hands;
namespace Neuralife.VirtualHand
{
    public class HoiTrackingTests
    {
        [Test] public void IgnoreBeforeRenderDuplicateAndRequireFreshPinch()
        {
            var gate=new BareHandContactCheck.Gate();
            Assert.True(gate.Accept(1,1,true,.1f,.027f));
            Assert.True(gate.Pinch);
            Assert.False(gate.Accept(1,1,true,.1f,.027f));
            Assert.True(gate.Accept(1,2,true,.1f,.036f));
            Assert.True(gate.Pinch);
            Assert.False(gate.Accept(1,2,false,.1f,.036f));
            Assert.False(gate.Accept(1,2,true,.1f,.01f));
            Assert.True(gate.Accept(1,3,true,.1f,.036f));
            Assert.False(gate.Pinch);
            Assert.True(gate.Accept(2,1,true,.1f,.036f));
            Assert.False(gate.Pinch);
        }

        [Test] public void RejectOldEpochFutureAndExpiredBeforeObservingCrossHand()
        {
            var g=new BareHandContactCheck.Gate();
            Assert.True(g.Accept(5,4,true,.080f,.04f));
            Assert.False(g.Accept(4,100,true,.080f,.010f));
            Assert.False(g.Pinch);
            Assert.False(g.Accept(5,0,true,.080f,.010f));
            Assert.True(g.Accept(5,5,true,.080f,.010f));
            var frame=new BareHandJointFrame();
            frame.BeginFrame(2);
            for(int j=0;j<BareHandJointFrame.JointCount;j++)
                frame.SetJoint(XRHandJointIDUtility.FromIndex(j),new Pose(Vector3.up*.01f*j,Quaternion.identity));
            Assert.False(BareHandContactCheck.Timely(frame,1.9));
            Assert.True(BareHandContactCheck.Timely(frame,2.1));
            Assert.False(BareHandContactCheck.Timely(frame,2.151));
            frame.Clear();
            Assert.False(BareHandContactCheck.Timely(frame,2.1));
        }

        [Test] public void MissingJointsDoNotCreateZeroLengthOrBridgedBones()
        {
            var poses=new Pose[26]; var ok=new bool[26];
            for(int j=0;j<26;j++)
            {
                poses[j]=new Pose(Vector3.right*(.002f*j),Quaternion.identity);
                ok[j]=true;
            }
            ok[4]=false;
            var lengths=BareHandDualArmRig.BoneSpans(poses,ok);
            Assert.AreEqual(-1,lengths[0]);
            Assert.AreEqual(-1,lengths[4]);
            Assert.AreEqual(-1,lengths[5]);
            Assert.AreEqual(.012f,lengths[6],1e-6f);
            Assert.AreEqual(.002f,lengths[7],1e-6f);
        }

        [Test] public void FullJointCountCannotTurnAnAirGapIntoContact()
        {
            var input=new BareHandJointFrame();
            input.BeginFrame(1);
            for(int i=0;i<BareHandJointFrame.JointCount;i++)
                input.SetJoint(XRHandJointIDUtility.FromIndex(i),new Pose(Vector3.right*(.10f+.003f*i),Quaternion.identity));
            Assert.AreEqual(26,input.ValidJointCount);
            Assert.True(input.TryGetJoint(XRHandJointID.IndexTip,out var pose));
            Assert.Greater(BareHandContactCheck.CupGap(BareHandContactCheck.Center(input,1,pose.position,.008f),.008f),.05f);
            input.Expire(1.05,.15);
            Assert.True(input.IsTracked);
            input.Expire(1.16,.15);
            Assert.False(input.IsTracked);
            Assert.Greater(BareHandContactCheck.CupGap(Vector3.zero,.008f),.026f);
            Assert.AreEqual(.0266249f,BareHandContactCheck.CupGap(new Vector3(.051f,0,.051f),.008f),.000001f);
            Assert.AreEqual(0,BareHandContactCheck.CupGap(new Vector3(.0455f,0,0),.008f),.000001f);
        }
    }
}
