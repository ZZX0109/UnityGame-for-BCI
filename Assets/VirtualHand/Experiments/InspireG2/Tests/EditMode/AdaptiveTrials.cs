using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.G2.Tests
{
    public class AdaptiveTrials
    {
        [TestCase(0,44,0)][TestCase(1,38,25)][TestCase(2,47,-31)][TestCase(3,46,12)][TestCase(4,40,-18)]
        public void Transfer(int profile,int mm,float yaw)
        {
            var m=Mechanism.Load();
            var s=AdaptiveGrip.Config(profile,mm*.001f,new Vector3(-.016f,-.042f,0),yaw);
            var hand=new AdaptiveGrip(m,s);
            var sim=new Session(m);int frame=0;Row r=null;
            var p=AdaptiveGrip.Position(s);var dest=p+new Vector3(.036f,.089f,0);
            var up=Vector3.forward*.082f;
            var q0=s.attitude;
            Directory.CreateDirectory("Results/InspireG2");
            string path="Results/InspireG2/adaptive-"+profile+".jsonl";
            using var log=new StreamWriter(path);
            void Move(string state,int count,Vector3 c)
            {
                s.request=state;s.handGoal=c;
                for(int i=0;i<count;i++)
                {
                    var x=new Sample{source="MANUAL",time=frame*.025,frame=frame,manual=hand.Next(r?.solid)};
                    r=sim.Run(x,x.time,true,s);frame++;
                    r.session="offline-adaptive-"+profile;r.code=Environment.GetEnvironmentVariable("G2_SHA");
                    log.WriteLine(JsonUtility.ToJson(r));
                }
                var f=r.solid;
                TestContext.WriteLine($"metric {profile} {state} {frame} pos {(f.item.p*1000):F2} mask {f.padMask}/{f.mask} g {f.ground} rot {Quaternion.Angle(s.attitude,f.item.q):F1} err {hand.Residual*1000:F3}");
            }
            Move("rest",12,s.handGoal);
            Move("approach",40,p+up*.55f);Move("approach",48,p);
            hand.closing=true;Move("close",52,p);
            Move("lift",58,p+up);
            Move("carry",40,p+up+Vector3.right*.036f);Move("carry",60,dest+up);
            foreach(var axis in new[]{Vector3.right,Vector3.up,Vector3.forward})
            {
                s.attitude=Quaternion.AngleAxis(26,axis)*q0;Move("rotate",44,dest+up);
            }
            s.attitude=q0;Move("restore",48,dest+up);
            var landing=dest-Vector3.forward*.00055f;
            Move("lower",62,landing);
            Assert.True(r.solid.ground,"Do not release until supported");
            hand.closing=false;Move("release",50,landing);
            Move("retreat",65,dest+up);
            log.Close();
            var saved=Recording.Load(path,m);
            var replay=new Session(m);
            float pos=0,angle=0;int sustained=0;
            foreach(var original in saved)
            {
                var x=replay.Recompute(original,true);
                var f=original.solid;
                pos=Mathf.Max(pos,(f.item.p-x.solid.item.p).magnitude);
                var diff=f.item.q*Quaternion.Inverse(x.solid.item.q);
                angle=Mathf.Max(angle,2*Mathf.Atan2(new Vector3(diff.x,diff.y,diff.z).magnitude,Mathf.Abs(diff.w))*Mathf.Rad2Deg);
                if((original.setup.request=="rotate"||original.setup.request=="carry")&&!f.ground&&f.padMask==31)sustained++;
            }
            TestContext.WriteLine($"replay: {profile} sustained {sustained} err {pos*1000:F6} mm {angle:F6} deg");
            Assert.Greater(sustained,210);Assert.Less(pos,.0001f);Assert.Less(angle,.15f);
            Assert.Greater(r.solid.item.p.y-p.y,.070f);
            Assert.IsTrue(r.solid.ground&&r.solid.mask==0);
        }
    }
}
