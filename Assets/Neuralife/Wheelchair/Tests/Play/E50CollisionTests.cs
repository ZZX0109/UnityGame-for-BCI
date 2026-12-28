using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.Wheelchair.Tests
{
    public class E50CollisionTests
    {
        Transform stage,axle;
        WheelchairProfile profile;
        DockingTask task;
        ChairCollisionGuard guard;

        [SetUp]
        public void Build()
        {
            // Keep the fixture away from any previously loaded room.
            stage=new GameObject("Synthetic clearance checks").transform;
            stage.position=Vector3.up*75;
            axle=new GameObject("Axle").transform;
            axle.SetParent(stage,false);
            profile=WheelchairProfile.E50Preview();
            task=new DockingTask();
            guard=new ChairCollisionGuard();
            task.BindGeometry(axle,guard,profile,.9f);
        }
        [TearDown]
        public void Cleanup()=>Object.DestroyImmediate(stage.gameObject);

        Transform Obstacle(string name,Vector3 center,Vector3 size)
        {
            var t=new GameObject(name).transform;
            t.SetParent(stage,false);
            t.localPosition=center;
            t.gameObject.AddComponent<BoxCollider>().size=size;
            Physics.SyncTransforms();
            return t;
        }
        void Jambs(float width)
        {
            for(int s=-1;s<=1;s+=2)
                Obstacle("Jamb "+s,new Vector3(s*(.5f+width/4),1.05f,3),new Vector3(1-width/2,2.1f,.12f));
        }
        float Move(float z,float turn=0)=>guard.Move(axle,z,turn,profile.sweepResolution);

        [TestCase(.60f,false)]
        [TestCase(.62f,false)]
        [TestCase(.66f,true)]
        [TestCase(.80f,true)]
        [TestCase(.90f,true)]
        [TestCase(1.10f,true)]
        public void ForwardAndReverse(float width,bool passes)
        {
            Jambs(width);
            Assert.AreEqual(passes,Move(4)==1);
            if(!passes)StringAssert.Contains("Jamb",guard.Hit);
            axle.localPosition=Vector3.forward*4;
            Assert.AreEqual(passes,Move(-4)==1);
        }

        [Test]
        public void CriticalWidthAndDiagonal()
        {
            guard.ProjectDoor(axle,profile.width,out _,out float gap);
            Assert.That(gap,Is.EqualTo(0).Within(1e-5f));
            Jambs(.90f);
            axle.localPosition=Vector3.forward*1.6f;
            axle.localRotation=Quaternion.Euler(0,12,0);
            Assert.Less(Move(2.4f),1);
            StringAssert.Contains("Jamb 1",guard.Hit);
            Assert.AreEqual(1,Move(-.2f));
        }

        [Test]
        public void ObliqueTailAndTurningFootplate()
        {
            axle.localPosition=Vector3.forward*3.37f;
            axle.localRotation=Quaternion.Euler(0,45,0);
            guard.ProjectDoor(axle,.9f,out float trailing,out _);
            Assert.Less(trailing,0);
            axle.localRotation=Quaternion.identity;
            guard.ProjectDoor(axle,.9f,out trailing,out _);
            Assert.Greater(trailing,0);
            axle.localPosition=Vector3.zero;
            // The inner corner is 0.651 m from the pivot: outside the omni
            // wheel sweep (0.623 m), inside the footplate sweep (0.694 m).
            Obstacle("Leg",new Vector3(.47f,.35f,.47f),new Vector3(.02f,.70f,.02f));
            Assert.AreEqual(1,Move(0));
            Assert.Less(Move(0,Mathf.PI/2),1);
            StringAssert.StartsWith("Footplate",guard.Hit);
            Assert.AreEqual(1,Move(0,-.1f));
        }

        [Test]
        public void RetreatRevokesPassAndObstructionPreventsDock()
        {
            using var log=new TrialRecorder(Path.Combine(Application.temporaryCachePath,"E50Collision"),
                "Synthetic",profile,.9f,.02f,task.Target);
            void Observe(bool park=false)
            {
                Move(0);
                task.Observe(axle,new DriveSample{Valid=true,Park=park},!park,0,0,guard.Hit,.02f,log);
            }
            axle.localPosition=Vector3.forward*3.40f;
            Observe();Assert.IsTrue(task.PassedDoor);
            axle.localPosition=Vector3.forward*3.34f;
            Observe();Assert.IsFalse(task.PassedDoor);
            axle.localPosition=new Vector3(task.Target.x,0,task.Target.y);
            axle.localRotation=Quaternion.Euler(0,90,0);
            Obstacle("Table",new Vector3(2.4f,profile.tableHeight-.03f,4.5f),new Vector3(.8f,.06f,1.5f));
            for(int i=0;i<26;i++) Observe(true);
            Assert.IsTrue(task.Docked);
            Obstacle("Table leg",new Vector3(2.08f,.35f,4.39f),new Vector3(.035f,.7f,.035f));
            for(int i=0;i<30;i++) Observe(true);
            Assert.IsFalse(task.Docked || task.TableClear);
            StringAssert.StartsWith("Footplate 1/",task.FirstHit);
        }
    }
}
