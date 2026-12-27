using System;
using Neuralife.R4Interaction;

partial class Check
{
    static void TipSamples()
    {
        foreach(double dt in new[]{.01,.02,1.0/90})
        {
            var clock=new TipBatchClock();
            Expect(!clock.Note(double.NaN,out _) && !clock.Note(double.PositiveInfinity,out _),"invalid time");
            Expect(clock.Note(7,out bool first) && first && !clock.Current(7,dt),"new batch not complete");
            Expect(clock.Note(7,out first) && !first,"merge same batch");
            Expect(!clock.Note(6,out _) && clock.Current(7+dt,dt),"late batch cannot overwrite");
            Expect(clock.Consume(7+dt,dt) && !clock.Consume(7+dt,dt),"single use");
            Expect(!clock.Note(7,out _) && !clock.Current(7+dt,dt),"no replay into consumed batch");
            Expect(clock.Note(7+dt,out first) && first && !clock.Consume(7+3*dt,dt),"expired batch");
            Expect(clock.Note(7+4*dt,out first) && first && clock.Consume(7+5*dt,dt),"new batch after gap");
        }
        var bad=new TipContact();
        foreach(float value in new[]{float.NaN,float.NegativeInfinity,float.PositiveInfinity})
        {
            bad.Include(310,value,1,0,0,0);
            bad.Include(310,0,value,0,0,0);
            bad.Include(310,0,1,value,0,0);
            Expect(bad.Id==0,"invalid patch cannot claim a tip");
        }
        foreach(bool reverse in new[]{false,true})
        {
            var tip=new TipContact();
            for(int i=0;i<4;i++)
            {
                int j=reverse?3-i:i;
                tip.Include(310,j==2?-.0018f:j==3?-.0002f:-.0004f,j==2?.86f:1,j,0,0);
            }
            tip.Include(311,.0001f,1,0,0,0);
            Expect(tip.Id==310 && tip.X==0 && tip.Depth==.0018f && tip.WorkingFace,
                "deterministic point and worst penetration");
            tip.Include(311,0,.9f,0,0,0);
            tip.Include(310,0,1,0,0,0);
            Expect(tip.Id==-1 && !tip.WorkingFace,"conflicting tip cannot recover in same batch");
        }
        foreach(bool fine in new[]{false,true})
        foreach(int side in new[]{1,2})
        foreach(var scenario in new[]{"touch","separated","one_gap","back","infinite","conflict","lost_on_open"})
        {
            int tool=fine?302:301;
            var spec=new ToolSpec(fine);
            var clamp=new Clamp();
            var grip=new HandleGrip(side,7);
            var hints=new HintObserver(new Trace("test",17,"tips","Fake",.02),FeedbackMode.Fake,.02);
            var route=new JawFeedback();
            var state=new Transfer();
            bool success=scenario=="touch" || scenario=="lost_on_open";
            for(int tick=1;tick<=7;tick++)
            {
                bool missed=scenario=="lost_on_open" && tick==7;
                float gap=scenario=="separated" || missed?.00025f:0;
                var a=new TipContact();
                var b=new TipContact();
                a.Include(310,scenario=="one_gap"?.00025f:gap,
                    scenario=="back"?-1:scenario=="infinite"?float.PositiveInfinity:1,0,0,0);
                b.Include(310,gap,1,0,0,spec.Span);
                if(scenario=="conflict") a.Include(311,0,1,0,0,0);
                var p=new Pair{Left=a.Id,Right=b.Id,LeftDot=a.Dot,RightDot=b.Dot,Gap=spec.Span+2*gap,
                    Distance=b.Z-a.Z,Grip=grip,Fresh=true,Pinching=tick<7,HasTipBatch=true,
                    Penetration=Math.Max(a.Depth,b.Depth)};
                clamp.Tick(p,spec);
                Expect(clamp.Target==(success && tick>=3 && tick<=6?310:0),"tip acquisition "+scenario);
                Expect(clamp.Released==(scenario=="touch" && tick==7?310:0),"release qualification "+scenario);
                route.Begin(tick,grip,true);
                var sample=route.Sample(side,310,tool,6,state,a.WorkingFace?a.Id:0,a.Depth,0);
                hints.Observe(tick,sample);
                Expect(sample.Valid==(success && tick>=2 && !missed),"jaw proxy eligibility "+scenario);
            }
            Expect(hints.Fake.Received.Count==(success?1:0),"no false working-face feedback "+scenario);
            if(scenario=="lost_on_open") Expect(clamp.AwaitingOpen,"loss wins over simultaneous release");
            hints.Stop();
        }
        Console.WriteLine("PASS 28 jaw contact and feedback sequences, 3 fixed step intervals");
    }
}
