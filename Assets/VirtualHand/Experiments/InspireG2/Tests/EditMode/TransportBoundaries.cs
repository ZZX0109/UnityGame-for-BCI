using NUnit.Framework;
using UnityEngine;
using System;

namespace Neuralife.G2.Tests
{
    public class TransportBoundaries
    {
        Mechanism model;
        Session session;
        Setup config;
        float[] target;
        int id;
        [SetUp]public void Init()
        {
            model=Mechanism.Load();
            session=new Session(model);id=0;
            config=new Setup{movable=true,fixture=Fixture.Foam};
            target=GraspPose.Tripod(model,config);
        }
        Row Run(int n)
        {
            Row row=null;
            for(int j=0;j<n;j++)
            {
                var s=new Sample{frame=id,source="MANUAL",time=.025*id++,manual=target};
                row=session.Run(s,s.time,false,config);
            }
            return row;
        }
        void Raise()
        {
            Assert.True(Run(60).motion.grip);
            config.handGoal=Vector3.forward*.08f;
            Assert.Greater(Run(60).motion.position.z,.079f);
        }
        [Test]public void HorizontalMomentumAfterMidCarryRelease()
        {
            Raise();
            config.handGoal+=.15f*Vector3.up;var carried=Run(10).motion;
            Assert.Greater(carried.velocity.y,.12f);
            target=new float[13];
            var release=Run(4).motion;
            Assert.True(release.released&&!release.dropped);
            Assert.AreEqual(carried.velocity.y,release.velocity.y,.0001);
            config.handGoal=Vector3.zero;
            var flight=Run(2).motion;
            Assert.Greater(flight.position.y,release.position.y+.005f);
            Assert.Less(flight.velocity.z,release.velocity.z-.45f);
            var landed=Run(55).motion;
            Assert.True(landed.supported);Assert.Less(landed.velocity.magnitude,.0001);
            Assert.Greater(landed.position.y,flight.position.y);
        }
        [TestCase(false)][TestCase(true)]
        public void BrokenContinuityDropsWithoutReattachment(bool missingPacket)
        {
            Raise();
            if(missingPacket)config.dropEvery=1;else id+=8;
            var r=Run(1);
            Assert.True(r.motion.dropped);Assert.False(r.motion.grip);
            config.dropEvery=0;
            for(int i=0;i<20;i++)
            {
                var f=Run(1).motion;
                Assert.False(f.grip||f.released||f.dropped);
            }
            Assert.True(Run(1).motion.supported);
        }
        [Test]public void ContactCanRecoverBeforeSlidingOff()
        {
            Raise();
            config.friction=.02f;var sliding=Run(1).motion;
            Assert.True(sliding.slipping&&sliding.grip);
            config.friction=1.35f;var recovered=Run(20).motion;
            Assert.True(recovered.grip&&!recovered.slipping);
            Assert.Greater(recovered.slip,.001f);Assert.Less(recovered.slip,.004f);
            Assert.Greater(recovered.position.z,.076f);
            Assert.Less(recovered.velocity.magnitude,.001f);
        }
        [Test]public void UnavailableModesAndChangingGeometryAreRejected()
        {
            var s=new Setup{fixture=Fixture.Probe,movable=true};
            Assert.False(MotionFrame.Legal(s));
            Raise();
            config.thickness=.04f;
            Assert.Throws<InvalidOperationException>(()=>Run(1));
            config.friction=float.NaN;
            Assert.Throws<ArgumentException>(()=>Run(1));
        }
    }
}
