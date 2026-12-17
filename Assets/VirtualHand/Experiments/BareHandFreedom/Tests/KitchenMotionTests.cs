using System;
using System.IO;
using Neuralife.VirtualHand.TrackedTasks;
using NUnit.Framework;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Neuralife.VirtualHand
{
    // Input fixtures in metres. No prop writes, simulated ownership or pre-set task progress.
    public class KitchenMotionTests
    {
        GameObject table;
        SimulationMode previous;
        TrackedDesk desk;
        BilateralTaskSuite s=>desk.Suite;
        int step;
        const float Dt=.02f;
        readonly float[] pads={.008f,.008f,.008f,.008f,.008f};
        readonly Vector3[] tips=new Vector3[5],chain=new Vector3[15];

        [SetUp] public void SetUp()
        {
            step=0;
            previous=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            table.transform.localScale=new Vector3(.9f,.05f,.52f);
            desk=new TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null);
        }
        [TearDown] public void TearDown()
        {
            desk?.Dispose();
            Object.DestroyImmediate(table);
            Physics.simulationMode=previous;
        }
        void Input(int h,Vector3 p,Quaternion q,float half,int digit=1)
        {
            for(int j=0;j<5;j++)
            {
                float side=j==0?1:-1;
                tips[j]=p+q*(j==0 || j==digit?Vector3.forward*(side*(half+.008f)):Vector3.up*.19f);
                for(int k=0;k<3;k++) chain[j*3+k]=tips[j]+q*Vector3.forward*(side*(k+1)*.018f);
            }
            desk.Sample(h,true,tips,pads,new Pose(p+q*Vector3.up*.028f,q),step*Dt,chain);
        }
        void Sim()
        {
            desk.Step(step++,true);
            Physics.Simulate(Dt);
        }
        void Move(BilateralProp left,BilateralProp right,Vector3 at,Quaternion q=default,int digit=1)
        {
            if(q.Equals(default(Quaternion))) q=Quaternion.identity;
            float pressure=step==0?-.018f:.004f;
            Input(0,left.Initial,left.InitialRotation,left.Size.z*.5f-pressure);
            Input(1,at,right.InitialRotation*q,(right==s.Knife?.014f:right.Size.z*.5f)-pressure,digit);
            Sim();
            if(step>=4)
            {
                Assert.True(left.Held && right.Held,$"step {step} {s.StatusLine} L={left.Held} R={right.Held} grip={desk.Objects[1].Phase} p={right.Position:F4} q={right.Rotation.eulerAngles:F1}");
                Assert.True(left.Body.useGravity && right.Body.useGravity);
            }
        }
        Action capturePour;
        internal static void PreviewPour(TrackedDesk live,Action capture)
        {
            var prior=Physics.simulationMode;
            try
            {
                Physics.simulationMode=SimulationMode.Script;
                new KitchenMotionTests{desk=live,capturePour=capture}.PourAndRightJug(true);
            }
            finally { Physics.simulationMode=prior; }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PourAndRightJug(bool aligned)
        {
            var from=s.Jug.Initial;
            var above=from+Vector3.up*.155f;
            var destination=above+s.Jug.InitialRotation*new Vector3(aligned?-.248f:-.10f,0,-.02f);
            void Tick(Vector3 p,float angle=0) => Move(s.Cup,s.Jug,p,Quaternion.Euler(0,0,angle),2);
            for(int i=0;i<10;i++) Tick(from);
            for(int i=1;i<=80;i++) Tick(Vector3.Lerp(from,above,i/80f));
            for(int i=1;i<=125;i++) Tick(Vector3.Lerp(above,destination,i/125f));
            for(int i=1;i<=64;i++) Tick(destination,i);
            for(int i=0;i<37;i++)
            {
                Tick(destination,64);
                if(i==24 && aligned) capturePour?.Invoke();
            }
            Assert.True(s.Flowing && !s.PourSuccess,s.StatusLine);
            Assert.AreEqual(aligned,s.OnTarget,s.StatusLine);
            for(int i=63;i>=0;i--) Tick(destination,i);
            Debug.Log("pour aligned="+aligned+" "+s.StatusLine);
            Assert.AreEqual(aligned,s.PourSuccess,s.StatusLine);
            if(aligned) Assert.That(s.MilkInCupL,Is.InRange(.20f,.30f));
            else Assert.Greater(s.MilkSpilledL,s.SpillLimitL);
        }
        [Test] public void ThreeSeparateBladeStrokes()
        {
            desk.Select(1);
            Assert.AreEqual(3,desk.Objects.Count);
            Assert.IsNull(s.Potato.Root.GetComponent<FixedJoint>());
            Assert.That(s.Knife.Collider.bounds.size.z,Is.EqualTo(.002f).Within(.0001f));
            var grip=s.Knife.Initial+Vector3.right*.045f;
            var high=grip+Vector3.up*.112f;
            var centre=s.Potato.Initial+new Vector3(.08f,.0865f,0);
            void Tick(Vector3 p) => Move(s.Potato,s.Knife,p);
            for(int i=0;i<10;i++) Tick(grip);
            for(int i=1;i<=65;i++) Tick(Vector3.Lerp(grip,high,i/65f));
            for(int i=1;i<=75;i++) Tick(Vector3.Lerp(high,centre,i/75f));
            for(int n=1;n<=3;n++)
            {
                for(int i=1;i<=43;i++) Tick(centre-Vector3.up*(i*.001f));
                for(int i=0;i<8;i++) Tick(centre-Vector3.up*.043f);
                Debug.Log("blade "+s.StatusLine);
                Assert.AreEqual(n,s.SliceThicknessesM.Count,$"{s.StatusLine} blade={s.Knife.Position:F4} potato={s.Potato.Position:F4}");
                for(int i=42;i>=0;i--) Tick(centre-Vector3.up*(i*.001f));
            }
        }
        [Test] public void LidRequiresTurnRegripsAndSeparateLift()
        {
            desk.Select(2);
            Assert.AreEqual(2,desk.Objects.Count);
            Assert.IsNull(s.Jar.Root.GetComponent<FixedJoint>());
            var p=s.Lid.Initial;
            void Tick(float yaw,float lift=0) => Move(s.Jar,s.Lid,p+Vector3.up*lift,Quaternion.Euler(0,yaw,0));
            for(int i=0;i<10;i++) Tick(0);
            for(int i=1;i<=25;i++) Tick(i);
            Assert.False(s.Unlocked || s.LidLiftedOff);
            Assert.That(s.LidTurnProgress,Is.LessThan(.01f),"clockwise cannot earn turns");
            for(int n=0;n<15 && !s.Unlocked;n++)
            {
                for(int i=1;i<=90 && !s.Unlocked;i++) Tick(-i);
                if(s.Unlocked) break;
                for(int i=0;i<8;i++)
                {
                    Input(0,s.Jar.Initial,Quaternion.identity,.04f);
                    Input(1,p,Quaternion.identity,i<5?.06f:.021f);
                    Sim();
                    if(i==3) Assert.False(s.Lid.Held);
                }
            }
            Assert.True(s.Unlocked && !s.LidLiftedOff,s.StatusLine);
            for(int i=1;i<=60;i++) Tick(-90,i*.001f);
            Assert.True(s.LidLiftedOff,s.StatusLine);
            Debug.Log("cap "+s.StatusLine);
        }
        [TestCase(1)]
        [TestCase(2)]
        public void ToolAloneCannotEarnProgress(int mode)
        {
            desk.Select(mode);
            var p=mode==1?s.Knife.Initial+Vector3.right*.045f:s.Lid.Initial;
            var from=p;
            for(int i=0;i<190;i++)
            {
                if(mode==1)
                {
                    var high=s.Potato.Initial+new Vector3(.08f,.0865f,0);
                    p=i<65?from+Vector3.up*Mathf.Max(0,i-5)*(.112f/60):
                        i<140?Vector3.Lerp(from+Vector3.up*.112f,high,(i-65)/75f):
                        high-Vector3.up*(Mathf.Min(i-140,43)*.001f);
                }
                var q=mode==1?Quaternion.identity:Quaternion.Euler(0,-Mathf.Max(0,i-5),0);
                Input(1,p,q,(mode==1?.014f:.025f)+(i==0?.018f:-.004f));
                Sim();
                if(i>5) Assert.True((mode==1?s.Knife:s.Lid).Held);
            }
            Assert.Zero(s.SliceThicknessesM.Count);
            Assert.Zero(s.LidTurnProgress);
            Assert.False(s.LidLiftedOff);
        }

        [Test] public void LoadedThumbCanRollOntoItsShaftButNeverThroughTheAxis()
        {
            var p=s.Jug.Initial;
            void Frame(float thumb)
            {
                tips[0]=p+Vector3.forward*thumb;
                tips[1]=p-Vector3.forward*(step==0?.075f:.049f);
                for(int d=2;d<5;d++) tips[d]=p+Vector3.up*.16f;
                for(int d=0;d<5;d++)
                    for(int j=0;j<3;j++)
                        chain[d*3+j]=tips[d]+Vector3.forward*((d==0?1:-1)*(j+1)*.020f);
                desk.Sample(1,true,tips,pads,new Pose(p,Quaternion.identity),step*Dt,chain);
                Sim();
            }
            Frame(.075f); Frame(.049f); Frame(.049f);
            Assert.True(s.Jug.Held);
            Frame(.022f);
            Assert.True(s.Jug.Held && s.Jug.SupportMask==3);
            Frame(-.010f);
            Assert.False(s.Jug.Held);
        }

        [Test] public void UpturnedHandsCatchWithoutOwningAndWithdrawalDrops()
        {
            var centre=s.Jug.Initial;
            var shelf=centre+Vector3.down*.14f;
            for(int i=0;i<96;i++)
            {
                // Move the desk out from under a free body, leaving only measured palm support.
                if(i==0) { table.transform.position=Vector3.left*2; Physics.SyncTransforms(); }
                for(int h=0;h<2;h++)
                    Input(h,shelf+Vector3.up*.028f+Vector3.right*((h==0?-1:1)*(i<70?.04f:.2f)),Quaternion.Euler(0,0,180),.14f);
                Sim();
                Assert.False(s.Jug.Held || s.PourSuccess);
                if(i==3) Assert.That(GameObject.Find("Tracked palm 0").transform.position.y,Is.EqualTo(shelf.y).Within(.001f));
                if(i==60) Assert.That(s.Jug.Position.y,Is.InRange(shelf.y+.03f,shelf.y+.07f));
            }
            Assert.Less(s.Jug.Position.y,shelf.y-.1f);
        }
    }
}
