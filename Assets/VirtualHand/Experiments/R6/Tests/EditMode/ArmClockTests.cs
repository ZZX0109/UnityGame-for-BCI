using System.IO;
using NUnit.Framework;
using Neuralife.Integration;
public class ArmClockTests
{
    [Test] public void OncePerFreshDynamicPerSide()
    {
        using var log=new StreamWriter(Path.Combine(Arm7Tests.Root,"input-count.csv"));
        log.WriteLine("epoch,seq,side,tracked,dynamic,repeat,beforeRender,consumed");
        var c=new[]{new H39Clock(),new H39Clock()};
        for(int epoch=0;epoch<10;epoch++)for(int seq=1;seq<=72;seq++)for(int i=0;i<2;i++){
            bool valid=i==1||seq<30||seq>=40;
            int before=c[i].Consumed;
            bool first=c[i].Read(epoch,seq,valid),repeat=c[i].Read(epoch,seq,valid),late=c[i].Read(epoch,seq,true);
            Assert.AreEqual(valid,first);Assert.IsFalse(repeat||late);Assert.AreEqual(before+(valid?1:0),c[i].Consumed);
            log.WriteLine($"{epoch},{seq},{i},{valid},{first},{repeat},{late},{c[i].Consumed}");
            if(seq==50){c[i].Barrier(epoch,seq);Assert.IsFalse(c[i].Read(epoch,seq,true));}
        }
        Assert.AreEqual(620,c[0].Consumed);Assert.AreEqual(720,c[1].Consumed);
    }
}
