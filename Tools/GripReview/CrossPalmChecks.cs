using System;
using System.Numerics;
using Neuralife.VirtualHand;

static class CrossPalmChecks
{
    static void Check(bool condition,string reason)
    {
        if(!condition) throw new InvalidOperationException(reason);
    }

    internal static void Run()
    {
        var a=Vector3.Zero;
        var b=new Vector3(.025f,0,0);
        var c=new Vector3(.045f,0,0);
        var d=new Vector3(.066f,0,0);
        const float r=.027f;
        var palm=new Vector3(.055f,.016f,0);
        var turn=CrossPalmArc.Solve(a,b,c,d,palm,r,default,0,out float depth);
        Check(Math.Abs(depth-.011f)<1e-6f && turn.Degrees==12 && turn.Axis.Z<-.999f,"probe example");
        var q=turn.Rotation;
        float final=CrossPalmArc.Gap(a,Vector3.Transform(b,q),Vector3.Transform(c,q),
            Vector3.Transform(d,q),palm,r,out _);
        Check(final>=0,"crossing persists");
        var repeated=CrossPalmArc.Solve(a,b,c,d,palm,r,turn,0,out _);
        Check(repeated.Degrees==turn.Degrees,"repeated frame");
        var outside=new Vector3(.055f,.050f,0);
        var decay=CrossPalmArc.Solve(a,b,c,d,outside,r,turn,.02,out _);
        Check(Math.Abs(decay.Degrees-12*Math.Exp(-1d/3))<1e-5,"release decay");
        Check(CrossPalmArc.Solve(a,b,c,d,outside,r,turn,.075,out _).Degrees==0,"stale release");
        Check(!CrossPalmArc.Continuous(4,2,.02) && !CrossPalmArc.Continuous(4,3,.075) &&
              !CrossPalmArc.Continuous(4,3,0) && CrossPalmArc.Continuous(4,3,.02),"time boundaries");
        Check(CrossPalmArc.Solve(a,b,c,d,a,r,default,.02,out _).Degrees==0,"buried root");
        int tests=0, improved=0, residual=0;
        for(int i=-3;i<=17;i++)
        for(int j=-7;j<=7;j++)
        for(int k=-7;k<=7;k++)
        {
            var centre=new Vector3(i*.005f,j*.005f,k*.005f);
            var t=CrossPalmArc.Solve(a,b,c,d,centre,r,default,.01,out float initial);
            q=t.Rotation;
            var x=Vector3.Transform(b,q);
            var y=Vector3.Transform(c,q);
            var z=Vector3.Transform(d,q);
            float after=CrossPalmArc.Gap(a,x,y,z,centre,r,out _);
            Check(Math.Abs(t.Degrees)<=35 && after>=-initial-1e-6f,"worse depth");
            Check(Math.Abs(x.Length()-b.Length())<1e-6f &&
                Math.Abs((y-x).Length()-(c-b).Length())<1e-6f &&
                Math.Abs((z-y).Length()-(d-c).Length())<1e-6f,"segment length");
            if(initial>0 && after>-initial+1e-6f) improved++;
            if(after< -1e-6f) residual++;
            tests++;
        }
        Check(improved>0 && residual>0,"missing difficult contact");
        Console.WriteLine($"Cross palm proxy: 11 mm -> 0 mm at 12 degrees. {tests} samples, {improved} reduced, {residual} residual.");
    }
}
