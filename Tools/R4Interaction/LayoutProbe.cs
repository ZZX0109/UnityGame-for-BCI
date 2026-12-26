using System;
using System.Collections.Generic;
using Neuralife.R4Interaction;

partial class Check
{
    // Compare the same warmed API with a 12-prop array of evidence and two hands.
    // This is a managed allocation probe. It does not measure Unity or PhysX.
    static void LayoutProbe()
    {
        const int warmup=128, measured=4096;
        var layout=Item.Layout(12,17);
        var all=new List<Evidence>(layout.Length);
        foreach(var item in layout)
            all.Add(new Evidence{Id=item.Id,Fresh=true,Mask=item.Id==101?31:3});
        var gates=new[]{new Arbiter(),new Arbiter()};
        int Submit(int tick)
        {
            int sum=0;
            foreach(var gate in gates) sum+=gate.Choose(tick,all,0);
            return sum;
        }
        for(int i=1;i<=warmup;i++) Submit(i);
        int checksum=0;
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=1;i<=measured;i++) checksum+=Submit(warmup+i);
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        Expect(checksum==measured*202,"both hands select strongest evidence in dense layout");
        Console.WriteLine($"Arbiter 12 props x 2 hands x {measured} steps: {allocated} managed bytes");
    }
}
