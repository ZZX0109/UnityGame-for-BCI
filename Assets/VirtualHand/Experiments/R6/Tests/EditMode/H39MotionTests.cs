using UnityEngine;
using System.IO;
using NUnit.Framework;
using Neuralife.Integration;
using System.Linq;
public class H39MotionTests
{
    [Test] public void FiveIndependentDrivesAndCable()
    {
        using var p=new BWearPreview();
        var q=new float[20];var a=new float[20];var b=new float[20];
        float[] range=new float[4];float travel=0;
        var stats=new System.Text.StringBuilder("frame,pose,digit,angleDeg,residualDeg,holeMm,lengthErrorMm,strokeMm,converged,cable0mm,cable1mm,cable2mm,triangles,renderers\n");
        for(int i=0;i<16*12;i++)
        {
            int pose=H39Motion.Cycle(i/12f,q,a,b,out var wrist);
            p.Pose(q,wrist);
            if(System.Environment.GetEnvironmentVariable("B39_CHECK_EVERY_POSE")=="1"&&!string.IsNullOrEmpty(H39Tests.Output))
            {
                // Preserve this original hand-only wrist stress series (including extreme wrist roll).
                // Save every frame of the actual dropped-arm wrist test separately from the full-arm turn.
                p.Prop=pose==9?1:pose==11?2:0;
                H39DeliveryTests.Geometry(p,"F"+i.ToString("D3"));
                p.Render(7,false);H39Tests.Photo(p,"F"+i.ToString("D3"));
                p.Prop=0;
            }
            var before=p.BoneState();p.Render(5,false);
            CollectionAssert.AreEqual(before,p.BoneState());
            var rig=p.Linkage;
            for(int k=0;k<4;k++)
            {
                var s=rig.Chains[k];range[k]=Mathf.Max(range[k],s.Angle);
                stats.AppendLine(System.FormattableString.Invariant($"{i},{pose},{k},{s.Angle:F4},{s.Residual:F4},{s.HoleError:F6},{s.LengthError:F6},{s.Stroke:F3},{s.Valid},{rig.CableMm[0]:F3},{rig.CableMm[1]:F3},{rig.CableMm[2]:F3},{rig.Triangles},{rig.Draws}"));
            }
            travel=Mathf.Max(travel,Mathf.Abs(rig.CableTravelMm[0]));
            if(i%12==11)
            {
                H39Tests.Photo(p,"pose"+pose);
                if(pose==0||pose==11)
                {
                    p.Linkage.ShowRuler=pose==0;
                    for(int c=0;c<4;c++){p.Station=c;p.Render(5,false);H39Tests.Photo(p,$"view{pose}-{c}");}
                    p.Station=-1;p.Linkage.ShowRuler=false;
                }
            }
        }
        if(!string.IsNullOrEmpty(H39Tests.Output))File.WriteAllText(Path.Combine(H39Tests.Output,"chain.csv"),stats.ToString());
        Assert.IsTrue(range.All(v=>v>35));Assert.Greater(travel,1);
        Assert.AreEqual(35,p.Linkage.Items.Keys.Count(id=>id.StartsWith("H39_")));
    }
}
