using System.IO;
using Neuralife.VirtualHand.TrackedTasks;
using NUnit.Framework;
using UnityEngine;
namespace Neuralife.VirtualHand
{
    public class TrackedDeskTests
    {
        [Test]
        public void PourPadsRequireExteriorOppositionAndLiftUnderGravity()
        {
            var table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            var simulation=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                table.transform.localScale=new Vector3(.9f,.05f,.52f);
                using var desk=new TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null);
                var cup=desk.Suite.Cup;
                var jug=desk.Suite.Jug;
                var tips=new Vector3[5];
                var radii=new float[5];
                for(int j=0;j<5;j++) radii[j]=HandDisplayContacts.PadRadius(j,.062f);
                float y=0;
                void Tick(int step,float pressure,bool oppose=true)
                {
                    for(int h=0;h<2;h++)
                    {
                        var prop=h==0?cup:jug;
                        var centre=prop.Initial+Vector3.up*y;
                        float radius=prop.Size.x*.5f;
                        tips[0]=centre+Vector3.right*(radius+radii[0]-pressure);
                        tips[1]=centre+(oppose?Vector3.left:Vector3.right)*(radius+radii[1]-pressure);
                        tips[2]=centre+Vector3.forward*(radius-.01f);
                        tips[3]=tips[4]=Vector3.one;
                        desk.Sample(h,true,tips,radii,Pose.identity,.02*step);
                    }
                    desk.Step(step,true);
                    Physics.Simulate(.02f);
                }
                Tick(1,-.012f);Tick(2,.005f,false);Tick(3,.005f,false);
                Assert.False(cup.Held || jug.Held);
                Tick(4,-.010f);Tick(5,.005f);Tick(6,.005f);
                for(int i=7;i<62;i++)
                {
                    y=Mathf.Min(.08f,y+.002f);
                    Tick(i,.005f);
                    Assert.True(desk.Suite.BothSupported,"step "+i);
                }
                Assert.Greater(cup.Position.y-cup.Initial.y,.06f);
                Assert.Greater(jug.Position.y-jug.Initial.y,.06f);
                Assert.True(cup.Body.useGravity && jug.Body.useGravity);
                Tick(62,-.02f);
                Assert.False(cup.Held || jug.Held);
                for(int i=0;i<45;i++) Physics.Simulate(.02f);
                Assert.That(cup.Position.y,Is.EqualTo(cup.Initial.y).Within(.005f));
                Assert.That(jug.Position.y,Is.EqualTo(jug.Initial.y).Within(.005f));
            }
            finally { Physics.simulationMode=simulation;Object.DestroyImmediate(table); }
        }

        [Test]
        public void WrapOnMeasuredPhalangesLiftsBothVesselsWithLittleFingerBelowTable()
        {
            var table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            var simulation=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                table.transform.localScale=new Vector3(.9f,.05f,.52f);
                using var desk=new TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null);
                var tips=new Vector3[5];
                var chain=new Vector3[15];
                var radii=new[]{.008f,.008f,.008f,.008f,.008f};
                for(int step=0;step<=53;step++)
                {
                    for(int h=0;h<2;h++)
                    {
                        var prop=h==0?desk.Suite.Cup:desk.Suite.Jug;
                        var centre=prop.Initial+Vector3.up*(Mathf.Clamp(step-5,0,40)*.002f);
                        for(int j=0;j<5;j++)
                        {
                            var side=j==0 || step==1 || step==2?1:-1;
                            var edge=centre+Vector3.right*side*(prop.Size.x*.5f+(step==0 || step==50?.03f:.004f));
                            if(j>1) edge=centre+Vector3.down*.12f;
                            tips[j]=edge+Vector3.right*side*.02f;
                            for(int k=0;k<3;k++) chain[j*3+k]=edge+Vector3.forward*((k-1)*.02f);
                        }
                        if(step>50) chain[0]=centre; // a segment crossing the vessel cannot grab it
                        desk.Sample(h,true,tips,radii,new Pose(centre,Quaternion.identity),step*.02,chain);
                    }
                    desk.Step(step,true);
                    Physics.Simulate(.02f);
                    if(step<=2 || step>=50) Assert.False(desk.Suite.Cup.Held || desk.Suite.Jug.Held);
                    if(step>=5 && step<50) Assert.True(desk.Suite.BothSupported,"step "+step);
                    if(step==49) foreach(var c in desk.Objects) Assert.Greater(c.Lift,.06f);
                }
            }
            finally { Physics.simulationMode=simulation;Object.DestroyImmediate(table); }
        }

        [Test]
        public void VesselDeepEntryAndLostTrackingCannotAcquire()
        {
            var table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                table.transform.localScale=new Vector3(.9f,.05f,.52f);
                using var desk=new TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null);
                var cup=desk.Suite.Cup;
                var fingers=new Vector3[5];
                var radii=new[]{.008f,.008f,.008f,.008f,.008f};
                int step=0;
                void Pair(float separation,bool valid=true)
                {
                    var v=Vector3.right*separation;
                    fingers[0]=cup.Position+v;
                    fingers[1]=cup.Position-v;
                    fingers[2]=fingers[3]=fingers[4]=Vector3.one;
                    desk.Sample(0,valid,fingers,radii,Pose.identity,++step*.02);
                    desk.Step(step,true);
                }
                Pair(.065f);
                Pair(.021f); Pair(.021f); Pair(.021f);
                Assert.False(cup.Held);
                Pair(.065f);
                Pair(.041f);Pair(.041f);Pair(.041f);
                Assert.True(cup.Held);
                StringAssert.Contains("已握持",desk.Objects[0].SupportText(0));
                Pair(.041f,false);
                Assert.AreEqual("未追踪",desk.Objects[0].SupportText(0));
                Assert.False(cup.Held);
                Pair(.041f);Pair(.041f);Pair(.041f);
                Assert.False(cup.Held);
            }
            finally { Object.DestroyImmediate(table); }
        }

        [TestCase(0)]
        [TestCase(1)]
        public void ADeepMiddleFingerCannotPassThroughEitherVessel(int hand)
        {
            var table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            var space=new GameObject("Tracking space");
            try
            {
                table.transform.localScale=new Vector3(.9f,.05f,.52f);
                table.transform.rotation=Quaternion.Euler(0,19,0);
                space.transform.rotation=Quaternion.Euler(0,-22,0);
                using var desk=new TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null);
                var vessel=desk.Objects[hand];
                var solver=new HandDisplayContacts();
                var poses=new Pose[BareHandJointFrame.JointCount];
                Vector3 side=table.transform.right*(hand==0?-1:1);
                var origin=vessel.item.Position+side*.10f;
                for(int i=0;i<poses.Length;i++)
                    poses[i]=new Pose(space.transform.InverseTransformPoint(origin),Quaternion.identity);
                for(int k=0;k<4;k++)
                    poses[12+k].position=space.transform.InverseTransformPoint(origin-side*(.035f*k)+table.transform.forward*.009f);
                var raw=poses[15].position;
                Assert.Less(vessel.Gap(space.transform.TransformPoint(raw),0,out _),-.02f);
                solver.Prepare(poses,Vector3.up,.062f);
                solver.Constrain(desk,space.transform);
                solver.Apply(poses);
                Assert.AreEqual(raw,solver.BeforeDisplay[15].position);
                for(int k=12;k<15;k++)
                {
                    Assert.That(Vector3.Distance(poses[k].position,poses[k+1].position),Is.EqualTo(.035f).Within(.00001f));
                    for(int i=0;i<=4;i++)
                    {
                        var centre=Vector3.Lerp(poses[k].position,poses[k+1].position,i*.25f)+solver.WristOffset;
                        Assert.GreaterOrEqual(vessel.Gap(space.transform.TransformPoint(centre),0,out _),0);
                    }
                }
                Assert.False(vessel.item.Held);
            }
            finally { Object.DestroyImmediate(table); Object.DestroyImmediate(space); }
        }

        [Test]
        public void DisplayPadsStopAtCupAndTableWithoutEditingInput()
        {
            var table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            var space=new GameObject("Tracking space");
            try
            {
                table.transform.localScale=new Vector3(.9f,.05f,.52f);
                using var desk=new TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null);
                var solver=new HandDisplayContacts();
                var poses=new Pose[BareHandJointFrame.JointCount];
                var cup=desk.Suite.Cup;
                for(int f=0;f<5;f++)
                {
                    var edge=cup.Position+(f==0?Vector3.right:Vector3.left)*(.0375f+.002f);
                    if(f>1) edge=new Vector3(.25f,.022f,.04f*f);
                    for(int j=0;j<5;j++)
                        poses[1+5*f+j]=new Pose(edge+Vector3.up*((4-j)*.02f),Quaternion.identity);
                }
                var before=poses[5].position;
                solver.Prepare(poses,Vector3.forward,.062f);
                solver.Constrain(desk,space.transform);
                Assert.AreEqual(before,poses[5].position);
                solver.Apply(poses);
                Assert.AreEqual(solver.BeforeDisplay[2].position,poses[2].position);
                for(int k=2;k<5;k++)
                    Assert.AreEqual(Vector3.Distance(solver.BeforeDisplay[k].position,solver.BeforeDisplay[k+1].position),
                        Vector3.Distance(poses[k].position,poses[k+1].position),.00001f);
                for(int f=0;f<5;f++)
                {
                    float r=HandDisplayContacts.PadRadius(f,.062f);
                    Vector3 centre=poses[5+5*f].position+solver.WristOffset+Vector3.up*(.85f*r);
                    Assert.Less(desk.TablePush(centre,r),.0001f,"table digit "+f);
                    Assert.Greater(desk.NearestGap(centre,r),-.0001f,"cup digit "+f);
                }
                Assert.False(cup.Held);
            }
            finally { Object.DestroyImmediate(table);Object.DestroyImmediate(space); }
        }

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
