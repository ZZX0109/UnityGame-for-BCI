using System.IO;
using Neuralife.VirtualHand.TrackedTasks;
using NUnit.Framework;
using UnityEngine;
namespace Neuralife.VirtualHand
{
    public class TrackedDeskTests
    {
        [Test] public void EmptyAndLostHandsNeverScoreOrRetain()
        {
            var table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                table.transform.localScale=new Vector3(.9f,.05f,.52f);
                using var desk=new TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null);
                var fingers=new Vector3[5];
                var radii=new[]{.008f,.008f,.008f,.008f,.008f};
                for(int i=0;i<7;i++)
                {
                    desk.Select(i);
                    Assert.IsNotEmpty(desk.Objects);
                    for(int k=0;k<4;k++)
                    {
                        for(int h=0;h<2;h++) desk.Sample(h,k<2,fingers,radii,Pose.identity,.02*k);
                        desk.Step(k,true);
                    }
                    foreach(var c in desk.Objects) Assert.False(c.item.Held);
                    Assert.False(desk.Suite.PourSuccess || desk.Suite.TrayDelivered ||
                        desk.Suite.LidLiftedOff || desk.Suite.CapSeated);
                    Assert.AreEqual(0,desk.Suite.SliceThicknessesM.Count);
                }
            }
            finally { Object.DestroyImmediate(table); }
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(6)]
        public void MeasuredPairsAcquireAndRelease(int mode)
        {
            var table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                table.transform.localScale=new Vector3(.9f,.05f,.52f);
                using var desk=new TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null);
                desk.Select(mode);
                var s=desk.Suite;
                var left=new[]{s.Cup,s.Holder,s.JarGrip,s.Cap,s.Tray,null,desk.Objects[0].item}[mode];
                var right=new[]{s.Jug,s.Knife,s.Lid,s.Pen,s.Tray,null,null}[mode];
                var radii=new[]{.008f,.008f,.008f,.008f,.008f};
                for(int k=0;k<5;k++)
                {
                    void Input(int h,BilateralProp prop)
                    {
                        var p=prop.Position;
                        float radius=prop.Size.z*.5f;
                        if(prop==s.Tray) {p+=new Vector3(h==0?-.115f:.115f,.021f,0);radius=.006f;}
                        var offset=Vector3.forward*(radius+.0078f);
                        var tips=new[]{p+offset,p-offset,Vector3.one,Vector3.one,Vector3.one};
                        desk.Sample(h,k<4,tips,radii,Pose.identity,(k+1)*.02);
                    }
                    Input(0,left);
                    if(right!=null) Input(1,right);
                    desk.Step(k,true);
                    if(k==3)
                    {
                        Assert.True(left.Held,left.Name);
                        if(right!=null) Assert.True(right.Held,right.Name);
                        if(mode==4) Assert.True(s.TrayCarriedByBothHands);
                    }
                }
                foreach(var c in desk.Objects) Assert.False(c.item.Held);
            }
            finally { Object.DestroyImmediate(table); }
        }

        [TestCase(0)] [TestCase(1)]
        public void OpposedContactRequiredAndRecoveryRequiresClearance(int h)
        {
            var table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                using var desk=new TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null);
                desk.Select(5);
                var c=desk.Objects[0];
                var p=c.item.Position;
                var v=new[]{p-Vector3.right*.024f,p+Vector3.right*.024f,p+Vector3.forward*.024f,Vector3.one,Vector3.one};
                var r=new[]{.008f,.008f,.008f,.008f,.008f};
                double time=0;
                void Next(bool ok=true) {
                    desk.Sample(h,ok,v,r,Pose.identity,time+=.02);
                    desk.Step((int)(time*50),true);
                }
                Next();Next();Next();
                Assert.True(c.item.Held);
                Next(false);Next();Next();
                Assert.False(c.item.Held);
                for(int i=0;i<3;i++) v[i]+=Vector3.up;
                Next();
                for(int i=0;i<3;i++) v[i]-=Vector3.up;
                Next();Next();Next();
                Assert.True(c.item.Held);
            }
            finally { Object.DestroyImmediate(table); }
        }
    }
}
