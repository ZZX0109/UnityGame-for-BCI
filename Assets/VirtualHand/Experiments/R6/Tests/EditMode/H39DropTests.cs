using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;

// Exercise the unmodified 10 ms cup model. This does not invoke an XR device.
public class H39DropTests
{
    static readonly string[] Conditions={"immediate","confirmed","hold10","translate20","roll45","combined","open_in_air","release_on_table"};
    [Test] public void OfflineDropMatrix()
    {
        var report=new StringBuilder("case,assist,bindMs,firstLostPadMs,firstFailureMs,result,peakLiftMm,maxSlipMm,maxHeldShiftMm,endMs,held,released\n");
        var series=new StringBuilder("case,assist,stepMs,handX,handY,roll,pads,held,owner,cupX,cupY,cupZ,slip,reason\n");
        using var preview=new BWearPreview();
        foreach(var name in Conditions)foreach(bool assist in new[]{false,true})
        {
            var fit=new BFit{subject="B.drop.offline"};
            var a=new BCup(fit,.55f,assist);var b=new BCup(fit,.55f,assist);
            int bound=-1,lost=-1,fail=-1;
            float peak=0,slip=0,drift=0;
            Vector3 offset=default;
            int end=name=="hold10"?12600:6500;
            bool move=name=="translate20"||name=="combined";
            bool rotate=name=="roll45"||name=="combined";
            BCup.Tick t=null;
            for(int ms=0;ms<=end;ms+=10)
            {
                float Ramp(int start,int length)=>Mathf.SmoothStep(0,1,(ms-start)/(float)length);
                int lift=name=="immediate"?600:1450;
                float reach=1-Ramp(0,600);
                float x=-.07f*reach+(move?.2f*Ramp(2600,2300):0);
                float y=.05f*reach+.1f*(Ramp(lift,980)-(name=="release_on_table"?Ramp(3500,1000):0));
                float angle=rotate?45*(Ramp(2680,900)-Ramp(3900,900)):0;
                var rot=Quaternion.AngleAxis(angle,Vector3.forward);
                int release=name=="open_in_air"?3100:name=="release_on_table"?5100:20000;
                float curl=.79f*(Ramp(600,325)-Ramp(release,300));
                var q=new float[20];
                for(int i=0;i<20;i+=4){q[i]=curl;q[i+1]=.8f*curl;q[i+2]=.76f*curl;q[i+3]=i==0?.5f-.15f*curl:.5f;}
                var src=new DualPanel.InputRow{seq=ms/10,ms=ms,side=0,wrist=new[]{x,y,.03f*reach},controls=q,
                    rotation=new[]{rot.x,rot.y,rot.z,rot.w},command=ms<=600||ms>=release?"OPEN":"CLOSE"};
                var baseline=a.Step(src,ms);
                t=b.Step(src,ms);
                preview.Pose(t.q,t.wrist);preview.Linkage.Update(5,false,true);preview.Linkage.Clear();
                Assert.AreEqual(JsonUtility.ToJson(baseline),JsonUtility.ToJson(t),"First differing tick "+ms);
                if(bound<0&&t.held){bound=ms;offset=t.item-t.hand;}
                if(lost<0&&t.lost!=0)lost=ms;
                peak=Mathf.Max(peak,1000*t.item.y);slip=Mathf.Max(slip,1000*t.slip);
                if(t.held)drift=Mathf.Max(drift,1000*(t.item-t.hand-offset).magnitude);
                series.AppendLine(FormattableString.Invariant($"{name},{assist},{ms},{t.hand.x:R},{t.hand.y:R},{angle:F2},{t.pads},{t.held},{t.holdId},{t.item.x:R},{t.item.y:R},{t.item.z:R},{t.slip:R},{t.fault}"));
                if(!string.IsNullOrEmpty(t.fault)){fail=ms;break;}
            }
            string result=bound<0?"never_held":fail>=0?t.fault:t.released?"released":t.held?"retained":"unbound";
            report.AppendLine(FormattableString.Invariant($"{name},{assist},{bound},{lost},{fail},{result},{peak:F3},{slip:F3},{drift:F3},{t.ms},{t.held},{t.released}"));
        }
        if(!string.IsNullOrEmpty(H39Tests.Output))
        {
            File.WriteAllText(Path.Combine(H39Tests.Output,"drop.csv"),report.ToString());
            File.WriteAllText(Path.Combine(H39Tests.Output,"drop-series.csv"),series.ToString());
        }
    }
}
