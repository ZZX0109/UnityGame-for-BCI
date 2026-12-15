using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.G2.Tests
{
    public class WalkSafetyTests
    {
        Mechanism model;
        Setup config;
        Session session;
        FingerWalk hand;
        Row row;
        int frame;

        [SetUp] public void Reset()
        {
            model=Mechanism.Load();
            config=DexterityWorld.Config(Arena.Transfer);
            hand=new FingerWalk(model,config.arena);
            session=new Session(model);
            row=null;frame=0;
        }

        Row Step()
        {
            var cmd=new Sample{source="MANUAL",frame=frame,time=frame*.025,manual=hand.Next(row?.solid)};
            row=session.Run(cmd,cmd.time,true,config);
            row.session="handling-test";
            frame++;
            return row;
        }

        [TestCase(false,0f,1.1f)]
        [TestCase(true,-.095f,1.1f)]
        [TestCase(true,0f,0f)]
        public void OpenMissedOrFrictionlessGripCannotLift(bool close,float offset,float friction)
        {
            var start=FingerWalk.Start(config);
            var goal=start+Vector3.up*offset;
            config.friction=friction;
            void Move(Vector3 target,int count)
            {
                config.handGoal=target;
                for(int i=0;i<count;i++)Step();
            }
            Move(goal+Vector3.forward*.034f,50);
            Move(goal,50);
            hand.Grip(close);
            int contacts=0;
            for(int i=0;i<48;i++)contacts|=Step().solid.mask;
            if(friction==0)Assert.AreNotEqual(0,contacts,"Control must first contact the ball");
            else Assert.AreEqual(0,contacts);
            var from=row.solid.wrist;
            config.handGoal=goal+Vector3.forward*.070f;
            for(int i=0;i<58;i++)
            {
                var f=Step().solid;
                Assert.Less(f.item.p.z-start.z,.01f,"Ball followed a failed pickup");
                if(friction>0)Assert.AreEqual(0,f.mask);
            }
            Assert.Greater(row.solid.wrist.z-from.z,.065f);
            Assert.True(row.solid.ground);
            Assert.AreEqual(0,row.solid.mask);
        }

        [TestCase(1,false)] // thumb only
        [TestCase(6,false)] // no opposing thumb
        [TestCase(5,true)]  // support transferred to table
        public void SupportLossDuringSwingCancelsAndDoesNotAutoResume(int mask,bool ground)
        {
            Assert.False(hand.Walk(1,1));
            hand.Grip(true);
            var supported=new SolidFrame{mask=7};
            for(int i=0;i<30;i++)hand.Next(supported);
            Assert.True(hand.Walk(2,1));
            for(int i=0;i<60&&hand.Swing==0;i++)hand.Next(supported);
            Assert.AreEqual(1,hand.Swing);
            hand.Next(new SolidFrame{mask=5});
            Assert.True(hand.Walking);
            hand.Next(new SolidFrame{mask=mask,ground=ground});
            Assert.False(hand.Walking);
            Assert.AreEqual(0,hand.Swing);
            Assert.IsNotEmpty(hand.fault);
            for(int i=0;i<110;i++)hand.Next(supported);
            Assert.AreEqual(0,hand.Completed);
            Assert.AreEqual(0,hand.Exchanges);
        }

        [Test] public void V5RejectsSplicedRecordingsAndWristJumps()
        {
            var first=Step();var second=Step();
            Assert.AreEqual(5,first.version);
            var path=Path.GetTempFileName();
            try
            {
                Row[] Load(Row a,Row b)
                {
                    File.WriteAllLines(path,new[]{JsonUtility.ToJson(a),JsonUtility.ToJson(b)});
                    return Recording.Load(path,model);
                }
                Assert.AreEqual(2,Load(first,second).Length);
                var q=second.solid.wristQ;
                second.solid.wristQ=new Quaternion(-q.x,-q.y,-q.z,-q.w);
                Assert.AreEqual(2,Load(first,second).Length);
                void Bad(Action<Row> edit)
                {
                    var copy=JsonUtility.FromJson<Row>(JsonUtility.ToJson(second));
                    edit(copy);
                    Assert.Throws<InvalidDataException>(()=>Load(first,copy));
                }
                Bad(r=>r.input.frame++);
                Bad(r=>r.input.time+=.01);
                Bad(r=>r.session="different-session");
                Bad(r=>r.setup.mass*=2);
                Bad(r=>r.setup.spawn.x+=.01f);
                Bad(r=>r.solid.wrist.y+=.01f);
                Bad(r=>r.solid.wristQ=Quaternion.AngleAxis(5,Vector3.up)*q);
                Bad(r=>r.version=4);
                Bad(r=>r.solid.meshContacts=1);
                first.solid.item.p.x+=.005f;
                Assert.Throws<InvalidDataException>(()=>Load(first,second));
            }
            finally{File.Delete(path);}
        }
    }
}
