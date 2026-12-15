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
