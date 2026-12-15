using NUnit.Framework;
using UnityEngine;
namespace Neuralife.G2
{
    public class HoiBenchTests
    {
        [Test] public void CornersCapsAndAxis()
        {
            var b=new Bench(Mechanism.Load());
            var s=new Setup{fixture=Fixture.Cylinder};
            Vector3 u=Vector3.Cross(Vector3.up,b.axis).normalized,v=Vector3.Cross(b.axis,u);
            float gap=b.Separation(u*.024f+b.axis*.018f,s);
            Debug.Log($"HOI cylinder clearance {gap*1000:F6} mm");
            Assert.AreEqual(.001071068f,gap,1e-7);
            Assert.AreEqual(-.019f,b.Separation(Vector3.zero,s),1e-7);
            Assert.AreEqual(0,b.Separation(b.axis*.019f,s),1e-7);
            s.fixture=Fixture.Foam;
            Assert.AreEqual(Mathf.Sqrt(3)*.005f-.006f,b.Separation(.024f*(u+v)+.018f*b.axis,s),1e-7);
        }
        [Test] public void InvalidCannotHold()
        {
            var b=new Bench(Mechanism.Load());
            var x=new Target{valid=true,q=new float[13]};
            var s=new Setup{fixture=Fixture.Probe,probe=1};
            Assert.Greater(b.Tick(x,0,s).zones[1].seconds,0);
            s.dropEvery=1;
            var dropped=b.Tick(x,.025,s);
            Assert.False(dropped.bilateral);
            foreach(var z in dropped.zones){Assert.False(z.valid);Assert.Zero(z.seconds);}
            s.dropEvery=0;
            s.fixture=Fixture.Missing;
            var missing=b.Tick(x,.05,s);
            Assert.False(missing.zones[1].valid);
            Assert.False(missing.bilateral);
        }
    }
}
