using System;
using System.Collections.Generic;
using Neuralife.R4Interaction;

partial class Check
{
    static void DesktopBoxes()
    {
        int cases=0, credited=0;
        const float radius=DropZone.DesktopRadius;
        Expect(!DropZone.ContainsBox(radius,float.NaN,0,.018f,0,0,0,0,.018f),"invalid box center");
        Expect(!DropZone.ContainsBox(radius,0,0,0,0,0,0,0,0),"missing box projection");
        Expect(!DropZone.ContainsBox(radius,0,0,.018f,0,0,float.NaN,0,.018f),"invalid box axis");
        Expect(!DropZone.ContainsBox(float.PositiveInfinity,0,0,.018f,0,0,0,0,.018f),"invalid disk");
        foreach(int count in new[]{6,12})
        foreach(int seed in new[]{17,81})
        foreach(var item in Item.Layout(count,seed))
        {
            if(item.Shape!=Form.Block && item.Shape!=Form.Eraser) continue;
            float x=item.Width/2, y=item.Height/2, z=item.Depth/2;
            const float c=.70710678f;
            foreach(int side in new[]{1,2})
            {
                void Test(float offset,float ax,float az,float bx,float bz,float cx,float cz,bool expected)
                {
                    cases++;
                    float dx=side==1?-offset:offset;
                    bool inside=DropZone.ContainsBox(radius,dx,0,ax,az,bx,bz,cx,cz);
                    Expect(inside==expected,"wrong box clearance");
                    var state=new Transfer();
                    int scores=0;
                    for(int step=1;step<=20;step++)
                    {
                        state.Step(new Observation{FixedStep=step,Fresh=true,Owner=step<3?side:0,
                            Bound=step<3,Raised=step<3,X=step==1?dx+.08f:dx,IntendedRelease=step==3,
                            Inside=step<19?inside:step==20,Still=step>=3,Supported=step>=3},
                            item.SettleSteps,kind=>{ if(kind=="placed") scores++; });
                        if(step==17) Expect(!state.Scored,"early credit for box");
                        if(step==18) Expect(state.Settled==expected,"box needs 16 steps inside");
                    }
                    Expect(!state.Settled && !state.AwaitingRest && state.Scored==expected &&
                        scores==(expected?1:0),"leaving the circle clears current rest without inventing a score");
                    credited+=scores;
                }
                // Same center, different yaw or tilt. The width-only test
                // would have credited every row, including the overhangs.
                Test(.038f,x,0,0,0,0,z,false);
                Test(.035f,x,0,0,0,0,z,true);
                Test(.035f,x*c,-x*c,0,0,z*c,z*c,false);
                Test(.032f,x*c,-x*c,0,0,z*c,z*c,true);
                Test(.032f,x*c,0,-y*c,0,0,z,false);
                Test(.028f,x*c,0,-y*c,0,0,z,true);
            }
        }
        Expect(cases==240 && credited==120,"incomplete desktop box matrix");
        Console.WriteLine($"PASS {cases} desktop box transfers: {credited} inside, {cases-credited} overhanging");
    }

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
