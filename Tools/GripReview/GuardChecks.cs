using System;
using Neuralife.VirtualHand.TrackedTasks;

// Deterministic A/B on the recovery predicates only. A true result here is
// permission to wait for evidence, not an acquisition or a measured success.
static class GuardChecks
{
    static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    static void Main()
    {
        CrossPalmChecks.Run();
        int tested=0, extra=0, removed=0;
        foreach(float alignment in new[]{-1f,-.65f,-.4f,0f})
        foreach(int pair in new[]{3,5,6})
        for(int i=-10;i<=70;i++)
        for(int j=-10;j<=70;j++)
        {
            float a=i*.0001f, b=j*.0001f;
            bool legacy=CupGuard.NearPair(false,3,pair,a,b,alignment,1,1);
            bool candidate=CupGuard.NearPair(true,3,pair,a,b,alignment,1,1);
            Check(legacy==(alignment<=-.4f && a<=.006f && b<=.006f &&
                Math.Min(a,b)<=.0025f && (3&pair)!=0),"legacy gate changed");
            tested++;
            if(candidate && !legacy)
            {
                extra++;
                Check(pair==3 && alignment<=-.7f && a+b<=.006f,"unbounded dual gap");
            }
            if(!candidate && legacy) removed++;
            Check(!candidate || pair==3,"unconfirmed pair");
        }
        Check(extra>0 && removed>0,"missing differential coverage");
        Console.WriteLine($"A/B near-pair grid {tested}, added {extra}, rejected {removed}");

        int jitterOld=0, jitterNew=0, missing=0;
        for(int i=0;i<100;i++)
        {
            // At 100 Hz, a 5 Hz common-mode radial perturbation about 2.5 mm.
            float gap=.0025f+.0004f*(float)Math.Sin(Math.PI*i/10);
            if(CupGuard.NearPair(false,3,3,gap,gap,-1,1,1)) jitterOld++;
            if(CupGuard.NearPair(true,3,3,gap,gap,-1,1,1)) jitterNew++;
            double now=i*.001;
            if(CupGuard.CanSuspend(true,true,true,.0,0,0,now)) missing++;
            Check(!CupGuard.CanSuspend(false,true,true,.0,0,0,now),"legacy gap froze");
            Check(!CupGuard.CanSuspend(true,false,true,.0,0,0,now),"cold start");
            Check(!CupGuard.CanSuspend(true,true,false,.0,0,0,now),"other object");
            Check(!CupGuard.CanSuspend(true,true,true,.0,0,-1,now),"lost tracking");
            Check(!CupGuard.CanSuspend(true,true,true,.0,0,.001,now),"clock renewal");
            Check(CupGuard.Expired(0,now)==(i>=65),"weak deadline");
        }
        Check(jitterNew==100 && jitterOld<jitterNew && missing==45,"synthetic trace");
        Console.WriteLine($"Synthetic jitter predicate positive A={jitterOld} B={jitterNew} of 100, retained sample eligible {missing}/100 timestamps");
        Check(CupGuard.Expired(1,.9) && !CupGuard.Recent(.1,.09),"clock reversal");
        Check(!CupGuard.CanSuspend(true,true,true,.01,-1,.06,.08),"swallowed timeout");
        Check(!CupGuard.NearPair(true,3,3,.0028f,.0028f,-1,.84f,1),"wall switched");
        Check(CupGuard.NearPair(true,7,5,.0028f,.0028f,-1,1,1),"confirmed middle finger");
        Check(!CupGuard.NearPair(true,7,6,.0028f,.0028f,-1,1,1),"thumb lost");
        Check(CupGuard.Opened(.099f,.09f) && !CupGuard.Opened(.096f,.09f),"open gate");

        Check(CupGuard.CrossedCore(.034f,0,0,-.042f,0,0,.0375f,.05f),"compressed wall");
        Check(!CupGuard.CrossedCore(.034f,.06f,0,-.042f,.06f,0,.0375f,.05f),"above rim");
        Check(!CupGuard.CrossedCore(.04f,0,.031f,-.04f,0,.031f,.0375f,.05f),"tangent");
        Check(!CupGuard.CrossedCore(.04f,0,0,.033f,0,0,.0375f,.05f),"same side");
        Check(CupGuard.ClosestSide(.04f,-.1f,0,.04f,.1f,0,.05f,out float y)
            && Math.Abs(y-.5f)<1e-6f,"vertical");
        Check(CupGuard.ClosestSide(-.01f,0,.04f,.05f,0,.04f,.05f,out float x)
            && Math.Abs(x-1f/6)<1e-6f,"between quarter steps");
        Check(CupGuard.Subdivisions(.001f)==4 && CupGuard.Subdivisions(.09f)==16,"display bound");
        Console.WriteLine("PASS timing, occlusion, opening, opponent change and cylinder geometry");
    }
}
