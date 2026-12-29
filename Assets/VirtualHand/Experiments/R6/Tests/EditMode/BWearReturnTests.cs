using System;
using System.IO;
using NUnit.Framework;
using Neuralife.G2;
using UnityEngine;

// Read-only replay of the existing fixed-wrist counterexample. No solver or scene edits.
public class BWearReturnTests
{
    [Test] public void MeasureFirstFixedWristObstruction()
    {
        var model=Mechanism.Load();
        var run=new Session(model);
        var cfg=new Setup{movable=true,freeReturn=false,fixture=Fixture.Cylinder,wrap=true,
            thickness=.100f,diameter=.038f,mass=.060f,friction=.85f};
        int frame=0;Row row=null;
        var open=new float[13];
        void Move(float[] input,int count)
        {
            for(int j=0;j<count;j++)
            {
                double time=frame*.025;
                row=run.Run(new Sample{source="MANUAL",time=time,frame=frame++,manual=input},time,false,cfg);
            }
        }
        Move(open,32);
        var rest=row.motion.hand;
        var hold=GraspPose.Wrap(model,cfg);
        cfg.request="Wrap";Move(hold,75);
        cfg.handGoal=new Vector3(-.023f,.073f,.059f);Move(hold,106);
        Assert.True(row.motion.grip&&!row.motion.supported);
        cfg.handGoal=new Vector3(-.023f,.073f,0);Move(hold,84);
        cfg.request="Release";Move(open,46);
        var check=WrapReturnCheck.Measure(row);
        Assert.True(check.Blocked);Assert.AreEqual(5,check.Pad);
        var placed=row.motion.position;
        cfg.handGoal=Vector3.zero;
        var nominal=row.motion.hand;
        var speed=Vector3.zero;
        int first=-1;
        string csv="frame,returnStep,ms,pad,endpointGapMm,nominalErrorMm,observedErrorMm,pathDifferenceMm,pitchRad\n";
        // Compare with the unconstrained slew model from Transport.Advance.
        for(int j=0;j<116;j++)
        {
            var want=Vector3.ClampMagnitude((rest-nominal)*12,.16f);
            speed=Vector3.MoveTowards(speed,want,2.2f*.025f);
            if(Vector3.Dot(want,speed)>0&&(rest-nominal).magnitude<speed.magnitude*.025f)speed=(rest-nominal)/.025f;
            nominal+=.025f*speed;
            Move(open,1);
            float delta=Vector3.Distance(row.motion.hand,nominal)*1000;
            if(first<0&&delta>.01f)first=frame-1;
            csv+=FormattableString.Invariant($"{frame-1},{j},{(frame-1)*25},{check.Pad},{check.GapM*1000:F4},{nominal.magnitude*1000:F5},{row.motion.hand.magnitude*1000:F5},{delta:F6},{row.motion.pitchRad:F6}\n");
            Assert.Zero(row.motion.pitchRad);
        }
        var dir=Environment.GetEnvironmentVariable("B_WEAR_OUT");
        if(!string.IsNullOrEmpty(dir))File.WriteAllText(Path.Combine(dir,"fixed73.csv"),csv);
        Assert.GreaterOrEqual(first,343);
        Assert.Less(Vector3.Distance(placed,row.motion.position),.0002f);
        Assert.Greater(row.motion.hand.magnitude,.01f);
    }
}
