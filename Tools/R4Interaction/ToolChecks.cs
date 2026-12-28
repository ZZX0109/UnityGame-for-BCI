using Neuralife.R4Interaction;

partial class Check
{
    static void Tools()
    {
        Expect(PlateGeometry.Sphere(.055f,0,.015f)==PlateZone.Inside,"fruit clears inside");
        Expect(PlateGeometry.Sphere(.057f,0,.015f)==PlateZone.Lip,"fruit touches inside rim");
        Expect(PlateGeometry.Sphere(.082f,0,.015f)==PlateZone.Lip,"center outside still straddles lip");
        Expect(PlateGeometry.Sphere(0,.092f,.015f)==PlateZone.Outside,"fruit clears outside");
        Expect(PlateGeometry.Sphere(float.NaN,0,.015f)==PlateZone.Unknown,"invalid position");
        PlateZone Flat(float x,float z) => PlateGeometry.Box(x,z,.018f,0,0,0,0,.007f);
        Expect(Flat(.0529f,0)==PlateZone.Lip,"outer corners extend beyond width-only test");
        Expect(Flat(0,.060f)==PlateZone.Inside,"length tangent to lip");
        Expect(Flat(.093f,0)==PlateZone.Lip && Flat(.095f,0)==PlateZone.Outside,"outer box clearance");
        Expect(PlateGeometry.Box(.052f,0,.012728f,0,.005657f,0,0,.007f)==PlateZone.Inside,"tilt clears lip");
        Expect(PlateGeometry.Box(.053f,0,.012728f,0,.005657f,0,0,.007f)==PlateZone.Lip,"tilt crosses lip");
        Expect(PlateGeometry.Box(.1f,0,0,0,float.NaN,0,0,.007f)==PlateZone.Unknown,"invalid box axes");
        var route=new PlateRoute();
        var grip=new HandleGrip(1,32);
        int step=0;
        bool At(PlateZone zone,bool raised=true)
        {
            route.Observe(++step,zone,raised,true,false,false,grip);
            return route.Eligible;
        }
        Expect(!At(PlateZone.Inside),"inside pickup cannot cross rim");
        Expect(!At(PlateZone.Outside),"above outside");
        At(PlateZone.Lip,false);
        Expect(!At(PlateZone.Inside),"below lip");
        At(PlateZone.Outside);
        Expect(At(PlateZone.Inside),"clean crossing");
        At(PlateZone.Lip);
        Expect(!At(PlateZone.Inside),"cannot reuse an earlier crossing after drifting over the lip");
        At(PlateZone.Outside);
        Expect(At(PlateZone.Inside),"cross again after returning fully outside");
        Expect(At(PlateZone.Inside,false),"can lower inside plate");
        Expect(!At(PlateZone.Outside,false) && !route.Eligible,"cannot leave and reenter under rim");
        route.Observe(++step,PlateZone.Outside,true,false,true,false,grip);
        Expect(!At(PlateZone.Inside),"crossing not inherited");
        foreach(string issue in new[]{"missing","duplicate","lost","rebind","handoff","inside_gap","release_gap","settle_gap","roll"})
        {
            At(PlateZone.Outside);
            At(PlateZone.Lip);
            if(issue=="missing") At(PlateZone.Unknown);
            if(issue=="duplicate") route.Observe(step,PlateZone.Outside,true,true,false,false,grip);
            if(issue=="inside_gap") step++;
            At(PlateZone.Inside);
            if(issue=="release_gap") step++;
            var releaseGrip=issue=="lost"?default:issue=="rebind"?new HandleGrip(1,33):
                issue=="handoff"?new HandleGrip(2,32):grip;
            route.Observe(++step,PlateZone.Inside,false,false,true,true,releaseGrip);
            Expect(route.CanSettle==(issue=="settle_gap" || issue=="roll"),"bad release: "+issue);
            if(issue=="settle_gap") step++;
            if(issue=="roll") route.Observe(++step,PlateZone.Lip,false,false,true,false,grip);
            route.Observe(++step,PlateZone.Inside,false,false,true,false,grip);
            Expect(!route.CanSettle && !route.OutsideStep.HasValue && !route.InsideStep.HasValue,
                "stale crossing after "+issue);
        }
        foreach(var fine in new[]{false,true})
        {
            var spec=new ToolSpec(fine);
            float gap=spec.Max;
            for(int i=0;i<200;i++) gap=spec.Travel(gap,1,.02f);
            Expect(gap==spec.Min && (fine?gap<.015f:gap>.029f),"stroke");
            var clamp=new Clamp();
            Pair sample=new Pair{HasTipBatch=true,Fresh=true,Grip=new HandleGrip(2,17),Pinching=true,Gap=gap,Distance=spec.Span,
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
            var x=sample; x.HasTipBatch=false; Refuse(x,"stale tip IDs without a current collision batch");
            x=sample; x.Left=x.Right=0; Refuse(x,"empty / handle only");
            x=sample; x.Left=0; Refuse(x,"one jaw");
            x=sample; x.Left=310; Refuse(x,"different targets");
            x=sample; x.Reserved=true; Refuse(x,"hand owns target");
            x=sample; x.LeftDot=-1; Refuse(x,"reverse face");
            x=sample; x.Distance=0; Refuse(x,"same point");
            x=sample; x.Penetration=.003f; Refuse(x,"deep");
            x=sample; x.Gap=.05f; Refuse(x,"gap");
            Acquire(); x=sample; x.Pinching=false; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && x.Grip.Valid && clamp.Reason=="open","unclamp while holding");
            sample.Left=sample.Right=310; Acquire();
            x=sample; x.Grip=default; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Reason=="handle_lost","handle first");
            Refuse(sample,"no stale re-grip");
            Acquire(); x=sample; x.Slip=.004f; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Reason=="slip","slip");
            Acquire(); x=sample; x.Fresh=false; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Reason=="tracking","lost");
            Acquire(); x=sample; x.Broken=true; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Reason=="joint_lost","joint failure");
            Acquire(); x=sample; x.HandleOpening=true; x.Pinching=false;
            clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Released==0 && clamp.Reason=="handle_opening",
                "opening the hand must override simultaneous jaw release");
            Refuse(sample,"opening a hand must discard pending closure");
            Acquire(); x=sample; x.Broken=true; x.Pinching=false; clamp.Tick(x,spec);
            Expect(clamp.Target==0 && clamp.Reason=="joint_lost","joint failure must override simultaneous opening");
            foreach(string failure in new[]{"grip_changed","handle_lost","tracking","owned","no_batch","no_pair","different_targets","slip","penetration"})
            {
                Acquire();
                x=sample;
                x.Pinching=false;
                switch(failure)
                {
                    case "grip_changed": x.Grip=new HandleGrip(1,17); break;
                    case "handle_lost": x.Grip=default; break;
                    case "tracking": x.Fresh=false; break;
                    case "owned": x.Reserved=true; break;
                    case "no_batch": x.HasTipBatch=false; break;
                    case "no_pair": x.Left=0; break;
                    case "different_targets": x.Left=x.Right=311; break;
                    case "slip": x.Slip=.004f; break;
                    case "penetration": x.Penetration=.003f; break;
                }
                clamp.Tick(x,spec);
                Expect(clamp.Target==0 && clamp.Released==0 && clamp.Reason==failure,
                    "failure wins over opening: "+failure);
                Refuse(sample,"no re-clamp until rearmed");
            }
            Acquire();
            x=sample; x.Grip=new HandleGrip(2,18);
            clamp.Tick(x,spec);
            Expect(clamp.Reason=="grip_changed" && clamp.Target==0 && clamp.Released==0,"replaced joint");
            Acquire(); clamp.Reset(); Refuse(sample,"reset");
            CheckPlating(spec,sample);
        }
    }

    static void CheckPlating(ToolSpec spec,Pair sample)
    {
        var clamp=new Clamp();
        // Two distinct objects, one continuous handle grip. Simulate a late
        // interruption on a third attempt, after a correct crossing/release.
        foreach(int id in new[]{310,311,312,313})
        {
            var state=new Transfer();
            var route=new PlateRoute();
            var events=new System.Collections.Generic.List<string>();
            for(int tick=0;tick<=28;tick++)
            {
                var p=sample;
                p.Left=p.Right=id;
                p.Pinching=tick>0 && tick<9;
                if(tick==16 && id==312) p.Grip=default;
                if(tick==16 && id==313) p.Grip=new HandleGrip(1,19);
                clamp.Tick(p,spec);
                bool held=clamp.Target==id;
                bool open=clamp.Released==id;
                Expect(open==(tick==9),"release must be a single event for the correct object");
                bool inside=tick>=7;
                bool raised=tick>=5 && tick<8;
                route.Observe(tick+1,inside?PlateZone.Inside:PlateZone.Outside,raised,held,!held,open,p.Grip);
                if(open) Expect(route.OutsideStep==7 && route.InsideStep==8 && route.CanSettle,"record crossing steps");
                state.Step(new Observation{Fresh=true,Bound=held,Owner=held?3:0,
                    Raised=raised,Transported=route.Eligible,IntendedRelease=open,Inside=route.CanSettle,
                    Supported=tick>=10,Still=tick>=10},16,events.Add);
                if(tick<25) Expect(!state.Scored,"premature plate credit");
            }
            Expect(state.Scored==(id<=311),"plate requires uninterrupted grip");
            Expect(string.Join("/",events)==(id<=311?"grab/lift/release/placed":"grab/lift/release"),
                "plate transitions");
        }
    }
}
