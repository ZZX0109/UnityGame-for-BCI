using NUnit.Framework;
using UnityEngine;
namespace Neuralife.VirtualHand
{
    public sealed class DailyAdlBuildTests
    {
        [Test]
        public void HorizontalVesselRejectsInnerWallAndPushesOutAtBaseAndSide()
        {
            var root = new GameObject("Horizontal vessel");
            try
            {
                var w = new DailyWorld(root.transform);
                new PourTask().Build(w);
                var jug = w.Bodies[2].transform;
                jug.SetPositionAndRotation(new Vector3(1,.05f,0),Quaternion.Euler(0,30,90));
                Physics.SyncTransforms();
                w.Surfaces.Build(w);
                var col = w.Grips[16];
                Vector3 side = jug.TransformPoint(0,.09f,.0448f);
                Assert.True(w.Surfaces.Grip(col,side,out float gap,out _,out var n));
                Assert.Less(gap,.00001f);
                Assert.Greater(Vector3.Dot(n,jug.forward),.99f);
                Assert.False(w.Surfaces.Grip(col,jug.TransformPoint(0,.09f,.0422f),out _,out _,out _));
                var p = jug.TransformPoint(0,.09f,.02f);
                Assert.Greater(Vector3.Dot(w.Surfaces.Push(p,.008f,p),jug.forward),.032f);
                p = jug.TransformPoint(0,.004f,0);
                Assert.Greater(Vector3.Dot(w.Surfaces.Push(p,.022f,p),-jug.up),.025f);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void PreparedVesselQueriesKeepPerWallGapAndRefreshAfterTurn()
        {
            var root=new GameObject("Prepared vessel");
            try
            {
                var w=new DailyWorld(root.transform);
                new PourTask().Build(w);
                w.Surfaces.Build(w);
                var jug=w.Bodies[2].transform;
                foreach(float angle in new[]{0f,45f,-45f})
                {
                    jug.SetPositionAndRotation(new Vector3(.3f,.4f,.2f),Quaternion.Euler(0,angle,angle));
                    Physics.SyncTransforms();
                    w.Surfaces.Refresh();
                    var near=w.Surfaces.PrepareGrip(w.Grips[16]);
                    var far=w.Surfaces.PrepareGrip(w.Grips[24]);
                    Vector3 p=jug.TransformPoint(0,.09f,.0448f);
                    Assert.True(near.Sample(p,out float a,out var q,out var n));
                    Assert.True(far.Sample(p,out float b,out _,out _));
                    Assert.Less(a,.00001f);
                    Assert.Greater(b,.06f);
                    Assert.Greater(Vector3.Dot(n,jug.forward),.99f);
                    Assert.Less(Vector3.Distance(q,jug.TransformPoint(0,.09f,.045f)),.00001f);
                    Assert.False(near.Sample(jug.TransformPoint(0,.09f,.0422f),out _,out _,out _));
                    Assert.False(near.Sample(jug.TransformPoint(0,.189f,0),out _,out _,out _));
                }
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void UnmappedGripStillUsesTheCompoundSphereAxis()
        {
            var root=new GameObject("Unmapped sphere");
            try
            {
                root.AddComponent<Rigidbody>().isKinematic=true;
                var sphere=root.AddComponent<SphereCollider>();
                sphere.center=.03f*Vector3.right;
                sphere.radius=.01f;
                Physics.SyncTransforms();
                var probe=new DailySurfaces().PrepareGrip(sphere);
                Assert.True(probe.Sample(sphere.center+.02f*Vector3.up,out float gap,out var q,out var n));
                Assert.AreEqual(.01f,gap,.00001f);
                Assert.Greater(Vector3.Dot(n,Vector3.right),.999f);
                Assert.Less(Vector3.Distance(q,sphere.center+.01f*Vector3.up),.00001f);
                Assert.True(probe.Sample(sphere.center,out gap,out _,out n));
                Assert.AreEqual(0f,gap);
                Assert.Greater(Vector3.Dot(n,Vector3.right),.999f);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void TrayFingerCannotSwitchFacesThroughDeckAndTopOnlyContactCannotPinch()
        {
            var root = new GameObject("Tray");
            try
            {
                var w = new DailyWorld(root.transform);
                new TrayTask().Build(w);
                w.Surfaces.Build(w);
                var mid = w.Deck.transform.position;
                var push = w.Surfaces.Push(mid+Vector3.up*.006f,.008f,mid-Vector3.up*.024f);
                Assert.Less(push.y,-.020f);
                Assert.Greater(w.Surfaces.Push(mid,.008f,mid+Vector3.up*.02f).y,.014f);
                Assert.False(DailyInteraction.Opposed(Vector3.up,Vector3.up));
                Assert.True(DailyInteraction.Opposed(Vector3.up,Vector3.down));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void TraySupportRequiresClearanceAndContactUnderTheOwnedSide()
        {
            var root = new GameObject("Tray support");
            try
            {
                var w = new DailyWorld(root.transform);
                w.Table = w.Part(root.transform,PrimitiveType.Cube,"Table",Vector3.down*.022f,
                    new Vector3(.86f,.044f,.52f),Color.white).GetComponent<Collider>();
                new TrayTask().Build(w);
                w.Surfaces.Build(w);
                var deck = w.Bodies[3].transform;
                var p = deck.TransformPoint(-.174f,-.006f,0);
                Assert.False(w.Surfaces.UnderRail(1,p,out _,out _,out _));
                Assert.Less(w.Surfaces.Push(p,.008f,p).x,-.016f);
                deck.SetPositionAndRotation(deck.position+Vector3.up*.05f,Quaternion.Euler(5,28,4));
                w.Surfaces.Refresh();
                p = deck.TransformPoint(-.145f,-.006f,0);
                Assert.True(w.Surfaces.UnderRail(1,p,out float gap,out var contact,out var normal));
                Assert.AreEqual(0f,gap);
                Assert.Less(Vector3.Distance(contact,deck.TransformPoint(-.145f,-.007f,0)),.00001f);
                Assert.Greater(Vector3.Dot(normal,-deck.up),.999f);
                Assert.False(w.Surfaces.UnderRail(2,p,out _,out _,out _));
                Assert.False(w.Surfaces.UnderRail(1,p+deck.up*.012f,out _,out _,out _));
                Assert.False(w.Surfaces.UnderRail(1,p-deck.up*.008f,out _,out _,out _));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void CapRequiresSideContactAndRejectsDeepPenetrationAndTop()
        {
            var root = new GameObject("Crown");
            try
            {
                var w = new DailyWorld(root.transform);
                new BottleCapTask().Build(w);
                Physics.SyncTransforms();
                w.Surfaces.Build(w);
                var col=w.Grips[1];
                var t=col.transform;
                Assert.True(w.Surfaces.Grip(col,t.position+t.forward*.0248f,out float gap,out _,out _));
                Assert.AreEqual(0f,gap);
                Assert.False(w.Surfaces.Grip(col,t.position+t.forward*.013f,out _,out _,out _));
                Assert.False(w.Surfaces.Grip(col,t.position+t.up*.016f,out _,out _,out _));
                Assert.True(w.Surfaces.Grip(col,t.position+t.forward*.026f,out gap,out _,out _));
                Assert.Greater(gap,.0009f);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void SmallAirGapAboveBoardIsNotStable()
        {
            var root = new GameObject("Board");
            try
            {
                var w = new DailyWorld(root.transform);
                var task = new SliceTask();
                task.Build(w);
                Physics.SyncTransforms();
                StringAssert.Contains("stable=True",task.Tick(w,.01f).metrics);
                w.Bodies[1].transform.position += Vector3.up*.004f;
                Physics.SyncTransforms();
                StringAssert.Contains("stable=False",task.Tick(w,.01f).metrics);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(0,"Lacquer","Cap")]
        [TestCase(1,"Steel flask","Knurled lid")]
        [TestCase(2,"Glazed tumbler","Porcelain milk carafe")]
        [TestCase(3,"Potato section","Knife blade")]
        [TestCase(4,"Deck","Grip")]
        public void StartWithTwoGrips(int index,string a,string b)
        {
            var table=new GameObject("Fixture");
            try
            {
                var world=new DailyWorld(table.transform);
                IDailyTask[] tasks={new PenCapTask(),new BottleCapTask(),new PourTask(),new SliceTask(),new TrayTask()};
                tasks[index].Build(world);
                Physics.SyncTransforms();
                Assert.Contains(1,world.Ids);
                Assert.Contains(2,world.Ids);
                foreach(var col in world.Grips)Assert.IsTrue(col.enabled&&col.attachedRigidbody&&!col.isTrigger);
                var meshes=table.GetComponentsInChildren<MeshRenderer>();
                foreach(var name in new[]{a,b})Assert.IsTrue(System.Array.Exists(meshes,r=>r.enabled&&r.name==name&&r.sharedMaterial.shader.isSupported),name);
                Assert.IsFalse(tasks[index].Tick(world,0).success);
                if(index==0)Assert.Less(Mathf.Abs(world.Bodies[1].transform.right.y),.01f);
                if(index==2)Assert.AreEqual(32,world.Grips.Count);
                if(index==3)Assert.Greater(Mathf.Abs(world.Bodies[2].transform.right.y),.99f);
                if(index==4)Assert.Less(world.Bodies[1].position.y,.03f);
            }
            finally { Object.DestroyImmediate(table); }
        }
    }
}
