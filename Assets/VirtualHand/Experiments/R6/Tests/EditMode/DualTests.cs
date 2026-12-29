using Neuralife.Integration;
using NUnit.Framework;
public class DualTests
{
    [Test] public void HandCaptureRejectsGapsAndSideChanges(){
        foreach(bool side in new[]{false,true}){
            var p=new DualPanel(0,"fixture");
            p.BeginCapture();p.Advance(.025f);
            if(side)p.State.side=1;
            p.Advance(side?.025f:.251f);p.Seal();
            Assert.IsTrue(p.State.stopped);Assert.IsFalse(p.State.sealedPath);
        }
    }

    [Test] public void RecordBothSidesOnTheManualPath(){
        foreach(int side in new[]{0,1}){
            var p=new DualPanel(0,"synthetic-ui-path");
            p.State.side=side;
            int[] t={0,600,925,1400,1900,2150,2800,3100,3650,4100,4400,4750,5400,5500};
            float[] x={-.07f,0,0,0,0,0,.096f,.096f,.096f,.096f,.096f,.096f,.16f,.16f};
            float[] y={.05f,0,0,0,.065f,.065f,.065f,.065f,0,0,0,0,.06f,.06f};
            for(int ms=0;ms<5500;ms+=25){
                int j=System.Array.FindIndex(t,v=>v>ms);
                float u=UnityEngine.Mathf.SmoothStep(0,1,(ms-t[j-1])/(float)(t[j]-t[j-1]));
                float L(float a,float b)=>UnityEngine.Mathf.Lerp(a,b,u);
                float Depth(int k)=>k==0?.03f:k>=12?.02f:0;
                float Curl(int k)=>k>=2&&k<=9?.79f:0;
                p.Wrist[0]=L(x[j-1],x[j]);p.Wrist[1]=L(y[j-1],y[j]);p.Wrist[2]=L(Depth(j-1),Depth(j));
                p.Template(L(Curl(j-1),Curl(j)));
                if(ms==0)p.BeginCapture();else p.Advance(.025f);
            }
            p.Seal();Assert.IsTrue(p.State.sealedPath);
            Assert.AreEqual(220,p.State.recorded.Count);
            Assert.AreEqual(-.07f,p.State.recorded[0].wrist[0]);
            var dir=System.Environment.GetEnvironmentVariable("NL_DUAL_EXAMPLE");
            if(!string.IsNullOrEmpty(dir))p.Export(System.IO.Path.Combine(dir,side.ToString()));
        }
    }

    [Test] public void NoFutureFrameOrAutomaticResume(){
        var p=new DualPanel(5,"test");
        foreach(var c in p.Data.cases){
            Assert.AreEqual(c.R.hash,c.T.hash);
            for(int i=0;i<5400;i+=17){
                Assert.LessOrEqual(c.R.At(i).ms,i);
                Assert.LessOrEqual(c.T.At(i).ms,i);
            }
        }
        p.Seek(150);p.Toggle();p.Stop();p.Advance(1);p.Seek(0);p.Choose(4);
        Assert.AreEqual(150,p.State.ms);Assert.AreEqual(0,p.State.index);
    }
    [Test] public void ClutchHoldsSimAndConsumesNoOldTarget(){
        var p=new DualPanel(3,"test");
        for(int i=0;i<24;i++)p.Advance(.025f);
        Assert.NotNull(p.State.sim);
        var q=(float[])p.State.sim.Clone();p.Clutch();p.State.controls[4]=1;
        p.Advance(.2f);CollectionAssert.AreEqual(q,p.State.sim);
        p.Clutch();p.Advance(.025f);
        for(int i=0;i<13;i++)Assert.AreEqual(q[i],p.State.target[i],.001);
        p.Advance(.2f);Assert.True(p.State.stopped);
    }
}
