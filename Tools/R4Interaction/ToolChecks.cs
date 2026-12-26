using Neuralife.R4Interaction;

partial class Check
{
    static void Tools()
    {
        var route=new PlateRoute();
        Expect(!route.Advance(true,true,false,true),"inside pickup cannot cross rim");
        Expect(!route.Advance(true,true,true,false),"above outside");
        route.Advance(true,false,false,false);
        Expect(!route.Advance(true,true,false,true),"below lip");
        route.Advance(true,true,true,false);
        Expect(route.Advance(true,true,false,true),"clean crossing");
        Expect(route.Advance(true,false,false,true),"can lower inside plate");
        Expect(!route.Advance(true,false,true,false) && !route.Eligible,"cannot leave and reenter under rim");
        route.Advance(false,true,false,false);
        Expect(!route.Advance(true,true,false,true),"crossing not inherited");
        foreach(var fine in new[]{false,true})
        {
            var spec=new ToolSpec(fine);
            float gap=spec.Max;
            for(int i=0;i<200;i++) gap=spec.Travel(gap,1,.02f);
            Expect(gap==spec.Min && (fine?gap<.015f:gap>.029f),"stroke");
            var clamp=new Clamp();
            Pair sample=new Pair{Fresh=true,HandHeld=true,Pinching=true,Gap=gap,Distance=spec.Span,
                Left=311,Right=311,LeftDot=1,RightDot=1};
            void Refuse(Pair p,string message)
            {
                for(int k=0;k<5;k++) clamp.Tick(p,spec);
                Expect(clamp.Target==0,message);
            }
            void Acquire()
            {
                var open=sample; open.Pinching=false;
                clamp.Tick(open,spec);
                for(int j=0;j<3;j++)
                {
                    clamp.Tick(sample,spec);
                    Expect(clamp.Target==(j==2?sample.Left:0),"paired dwell");
                }
            }
            var x=sample; x.Left=x.Right=0; Refuse(x,"empty / handle only");
            x=sample; x.Left=0; Refuse(x,"one jaw");
            x=sample; x.Left=310; Refuse(x,"different targets");
            x=sample; x.Reserved=true; Refuse(x,"hand owns target");
            x=sample; x.LeftDot=-1; Refuse(x,"reverse face");
            x=sample; x.Distance=0; Refuse(x,"same point");
            x=sample; x.Penetration=.003f; Refuse(x,"deep");
            x=sample; x.Gap=.05f; Refuse(x,"gap");
            Acquire(); x=sample; x.Pinching=false; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && x.HandHeld && clamp.Reason=="open","unclamp while holding");
            sample.Left=sample.Right=310; Acquire();
            x=sample; x.HandHeld=false; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Reason=="handle_lost","handle first");
            Refuse(sample,"no stale re-grip");
            Acquire(); x=sample; x.Slip=.004f; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Reason=="slip","slip");
            Acquire(); x=sample; x.Fresh=false; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Reason=="tracking","lost");
            Acquire(); x=sample; x.Broken=true; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Reason=="joint_lost","joint failure");
            Acquire(); clamp.Reset(); Refuse(sample,"reset");
        }
    }
}
