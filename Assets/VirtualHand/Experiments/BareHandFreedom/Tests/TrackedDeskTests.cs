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
