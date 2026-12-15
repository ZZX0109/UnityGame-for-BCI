using System;
using UnityEngine;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Neuralife.G2.Tests
{
    public class ParallelTrial
    {
        [Serializable]class Paired
        {
            public string side,source="SYNTHETIC_CONTACT",trial="shared-240";
            public int frame;
            public double time,receivedTime;
            public Pose head=new Pose(new Vector3(0,1.58f,0),Quaternion.identity);
            public Pose[] tracked;
            public bool[] valid;
        }

        // One paired input file, consumed unchanged by the G2 lab and by the
        // original bare-hand replay test. Neither writer touches the other rig.
        [Test]public void GenerateSharedTrial()
        {
            string root="Results/InspireG2/";
            Directory.CreateDirectory(root);
            var path=root+"shared-input.jsonl";
            using(var outFile=new StreamWriter(path))
            for(int i=0;i<240;i++)
            {
                var sample=Inputs.Human(i,i*.025,.48f*(1-Mathf.Cos(i*Mathf.PI/60f)));
                foreach(bool left in new[]{true,false})
                {
                    var offset=new Vector3(left?-.18f:.18f,1.36f,.38f);
                    var rotation=Quaternion.Euler(58,0,0);
                    Pose ToPose(Vector3 p)
                    {
                        if(left)p.x=-p.x;
                        return new Pose(offset+rotation*p,rotation);
                    }
                    outFile.WriteLine(JsonUtility.ToJson(new Paired{frame=i,side=left?"Left":"Right",
                        time=sample.time,receivedTime=sample.time,tracked=sample.points.Select(ToPose).ToArray(),valid=sample.valid}));
                }
            }
            var m=Mechanism.Load();var s=new Session(m);var fk=new FK(m);
            var trial=Recording.Contact(path);Assert.AreEqual(240,trial.Length);
            using var w=new StreamWriter(root+"shared-g2.csv");
            w.WriteLine("trial,frame,time,source,mode,target_mm,feedback_mm,tip_x,tip_y,tip_z");
            foreach(var h in trial)
            {
                var row=s.Run(h,h.time,true,new Setup());
                Assert.True(row.target.valid);Assert.True(row.feedback.valid);
                Assert.AreEqual("SYNTHETIC_CONTACT",h.source);
                var p=h.points[10];fk.Set(row.target.q);float goal=fk.Gap*1000;fk.Set(row.feedback.q);
                w.WriteLine(FormattableString.Invariant($"shared-240,{h.frame},{h.time:R},{h.source},{row.target.algorithm},{goal:R},{fk.Gap*1000:R},{p.x:R},{p.y:R},{p.z:R}"));
            }
        }
    }
}
