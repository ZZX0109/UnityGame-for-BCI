using Neuralife.Integration;
using NUnit.Framework;
public class DualTests
{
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
