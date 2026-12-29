using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class DeskGraspIndexTests
    {
        static DeskGraspIndex.Fact[] Run(Action<DeskGraspIndex> act)
        {
            var path=Path.GetTempFileName();
            try {
                using(var index=new DeskGraspIndex(path,"synthetic","fixture"))act(index);
                return File.ReadAllLines(path).Select(x=>JsonUtility.FromJson<DeskGraspIndex.Fact>(x)).ToArray();
            }finally{File.Delete(path);}
        }

        static void Sample(DeskGraspIndex i,int step,int generation=1,string hand="left",
            int epoch=7,bool tracked=true,bool open=false,bool accepted=false,int seq=0) =>
            i.Observe(407,step,generation,hand,epoch,seq==0?step:seq,step*.02,tracked,3,
                open,accepted,Vector3.up,Quaternion.identity);

        [Test] public void ReleaseIsSingleAndRequiresOpenAndAccepted()
        {
            var rows=Run(i=>{
                Sample(i,1);Sample(i,1);Sample(i,2);
                Sample(i,3,0,open:true,accepted:true);Sample(i,4,0,open:true,accepted:true);
            });
            CollectionAssert.AreEqual(new[]{"start","hold","release"},rows.Select(x=>x.phase));
            Assert.AreEqual(1,rows.Select(x=>x.holdId).Distinct().Count());
            Assert.True(rows[1].supported);
            Assert.AreEqual(3,rows[2].seq);
            Assert.AreEqual(1,rows[2].pose[1]);
        }

        [TestCase(false,true,true,7,"left",2)]
        [TestCase(true,false,true,7,"left",2)]
        [TestCase(true,true,false,7,"left",2)]
        [TestCase(true,true,true,6,"left",2)]
        [TestCase(true,true,true,7,"right",2)]
        [TestCase(true,true,true,7,"left",1)]
        public void MissingEvidenceCannotRelease(bool tracked,bool open,bool accepted,int epoch,string owner,int seq)
        {
            var rows=Run(i=>{Sample(i,1);Sample(i,2,0,owner,epoch,tracked,open,accepted,seq);});
            Assert.AreEqual("cancel",rows.Last().phase);
        }

        [Test] public void SameHandRebindCannotInheritOpenRequest()
        {
            var rows=Run(i=>{
                Sample(i,1);
                i.PoseAccepted(407,SeatedHandSide.Left,true);
                Sample(i,2,2,open:i.RequestedOpen(407,FingerContactHand.Left));
                Assert.False(i.RequestedOpen(407,FingerContactHand.Left));
            });
            Assert.False(rows.Single(r=>r.generation==2 && r.phase=="start").explicitOpen);
        }

        [Test] public void PoseRequestCannotSurviveRecloseRetargetOrTransfer()
        {
            var rows=Run(i=>{
                i.PoseAccepted(407,SeatedHandSide.Left,true);
                Sample(i,1);
                Assert.False(i.RequestedOpen(407,FingerContactHand.Left));
                i.PoseAccepted(407,SeatedHandSide.Right,true);
                Assert.False(i.RequestedOpen(407,FingerContactHand.Left));
                i.PoseAccepted(407,SeatedHandSide.Left,true);
                Assert.True(i.RequestedOpen(407,FingerContactHand.Left),"Authored fallback open without profile");
                Assert.True(i.OwnsGeneration(407,1));
                Assert.False(i.OwnsGeneration(407,0));
                i.PoseAccepted(407,SeatedHandSide.Left,false);
                Assert.False(i.RequestedOpen(407,FingerContactHand.Left));
                i.PoseAccepted(407,SeatedHandSide.Left,true);
                i.PoseAccepted(406,SeatedHandSide.Left,true);
                Assert.False(i.RequestedOpen(407,FingerContactHand.Left));
                i.PoseAccepted(407,SeatedHandSide.Left,true);
                Sample(i,2,2,"right",8);
                Assert.False(i.RequestedOpen(407,FingerContactHand.Right));
                Assert.False(i.OwnsGeneration(407,1),"Old release after rebind");
                Assert.True(i.OwnsGeneration(407,2));
                i.PoseAccepted(407,SeatedHandSide.Right,true);
                Sample(i,3,0,"right",8,open:i.RequestedOpen(407,FingerContactHand.Right),accepted:true);
            });
            CollectionAssert.AreEqual(new[]{"start","cancel","start","release"},rows.Select(x=>x.phase));
        }

        [Test] public void TransferClosesBeforeNewGenerationAndFocusCancels()
        {
            var rows=Run(i=>{
                Sample(i,1);Sample(i,2,2,"right",8);i.Cancel("focus_lost");
                Sample(i,3,0,open:true,accepted:true);
            });
            CollectionAssert.AreEqual(new[]{"start","cancel","start","cancel"},rows.Select(x=>x.phase));
            Assert.AreNotEqual(rows[0].holdId,rows[2].holdId);
            Assert.AreEqual("focus_lost",rows.Last().reason);
        }
    }
}
