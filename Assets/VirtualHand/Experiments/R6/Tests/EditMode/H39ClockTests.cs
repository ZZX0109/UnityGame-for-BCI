using NUnit.Framework;
using Neuralife.Integration;

public class H39ClockTests
{
    [Test]
    public void LossDoesNotTransferAcrossHands()
    {
        var l=new H39Clock();var r=new H39Clock();
        Assert.True(l.Read(1,3,true));Assert.True(r.Read(1,3,true));
        Assert.False(l.Read(1,3,false));Assert.False(l.Visible);
        Assert.False(l.Read(1,3,true));Assert.False(l.Visible);
        Assert.True(r.Read(1,4,true));Assert.True(r.Visible);
        Assert.True(l.Read(1,5,true));
        Assert.False(r.Read(1,5,false));Assert.True(l.Visible);Assert.False(r.Visible);
        Assert.False(r.Read(1,5,true));Assert.True(r.Read(1,6,true));
        Assert.AreEqual(2,l.Consumed);Assert.AreEqual(3,r.Consumed);
    }
    [Test]
    public void FocusPauseSwitchRecenterAndLateCallbacks()
    {
        var c=new H39Clock();
        for(int epoch=1;epoch<=10;epoch++)
        {
            c.Barrier(epoch,2);
            Assert.False(c.Visible);
            Assert.False(c.Read(epoch,2,true));
            Assert.True(c.Read(epoch,3,true));
            Assert.False(c.Read(epoch,3,true));
            Assert.False(c.Read(epoch-1,30,true));
            Assert.True(c.Visible);
        }
        Assert.AreEqual(10,c.Consumed);
    }
}
