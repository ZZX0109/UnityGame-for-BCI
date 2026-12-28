using System;
using Neuralife.R4Interaction;

partial class Check
{
    // Moving each target's coordinate origin independently must never
    // affect its measured slip. Use binary fractions so translation is exact.
    static void SlipTranslations()
    {
        var random=new Random(1658);
        for(int trial=0;trial<4096;trial++)
        {
            var raw=new JawSlip();
            var moved=new JawSlip();
            var grip=new HandleGrip(1,1);
            int id=310,step=0,held=0;
            float offset=random.Next(8,80)/1024f;
            for(int i=0;i<16;i++)
            {
                int action=random.Next(13);
                if(action==0) id=621-id;
                if(action==1) grip=new HandleGrip(3-grip.Side,grip.Joint+1);
                if(action==2) grip=new HandleGrip(grip.Side,grip.Joint+1);
                step+=action==3?2:1;
                var a=new Pair{Left=id,Right=action==4?621-id:id,LeftDot=1,RightDot=1,
                               Grip=grip,Fresh=action!=5,HasTipBatch=action!=6};
                var b=a;
                float x=random.Next(-12,13)/4096f,y=random.Next(-12,13)/4096f,z=random.Next(-8,9)/4096f;
                float dx=(id==310?1:-1)*offset;
                float dy=grip.Side/32f;
                float dz=grip.Joint/64f;
                raw.Measure(step,held,ref a,x,y,z);
                moved.Measure(step,held,ref b,x+dx,y+dy,z+dz);
                if(a.SlipFor(id)!=b.SlipFor(id) || a.FirstPair!=b.FirstPair ||
                   a.SlipFor(621-id).HasValue || b.SlipFor(621-id).HasValue)
                    throw new Exception($"slip translation seed=1658 trial={trial} sample={i}");
                held=action>=8 && a.SlipFor(id).HasValue?id:0;
            }
        }
        Console.WriteLine("PASS 4096 independent slip translations, 65536 samples, seed=1658");
    }

    static void TargetSlip()
    {
        SlipTranslations();
        int cases=0;
        foreach(bool fine in new[]{false,true})
        foreach(int side in new[]{1,2})
        foreach(int original in new[]{310,311})
        foreach(int switchZone in new[]{6,7,0})
        foreach(int freeAt in new[]{9,10,11})
        foreach(bool open in new[]{false,true})
        {
            int tool=fine?302:301, neighbor=621-original;
            var spec=new ToolSpec(fine);
            var grip=new HandleGrip(side,9);
            var clamp=new Clamp();
            var motion=new JawSlip();
            var jaws=new JawFeedback();
            var states=new[]{new Transfer(),new Transfer()};
            var hints=new HintObserver(new Trace("test",17,"switch","Fake",.02,"fixture"),FeedbackMode.Fake,.02);
            for(int step=1;step<=16;step++)
            {
                int Tip(int zone) => step<6?original:step==6?
                    (switchZone==0 || switchZone==zone?neighbor:original):step<10?0:neighbor;
                bool press=step>=2 && step<=5 || step==6 && !open || step>=8 && step<=10 ||
                           step>=12 && (step<16 || !open);
                var pair=new Pair{Left=Tip(6),Right=Tip(7),Grip=grip,Fresh=true,HasTipBatch=true,
                    LeftDot=1,RightDot=1,Pinching=press,Distance=spec.Span,Gap=spec.Min};
                bool occupied=step>=8 && step<freeAt;
                clamp.ObserveReservation(ref pair,neighbor,occupied);
                // The target centers are 71 mm apart. Only motion along z on
                // the same center is a slip. A hold uses the original lock.
                float z=step==5?.001f:step==15?.002f:step==16?.0036f:0;
                motion.Measure(step,clamp.Target,ref pair,pair.Left==310?0:.071f,0,z);
                clamp.Tick(pair,spec);
                int expected=step==4 || step==5?original:step==14 || step==15?neighbor:0;
                Expect(clamp.Target==expected && clamp.Released==0,"wrong release or re-grip on target switch");
                if(step==6)
                    Expect(clamp.Reason=="different_targets" && !pair.SlipFor(original).HasValue &&
                           !pair.SlipFor(neighbor).HasValue,"motion inherited across targets");
                if(step==10)
                    Expect(clamp.Reason==(occupied?"owned":"retry_pinch") && !pair.SlipFor(neighbor).HasValue,
                           "new pair inherited velocity or occupied press");
                if(step==15 || step==16)
                    Expect(pair.SlipFor(neighbor)==z && !pair.SlipFor(original).HasValue &&
                           (step==15 || clamp.Reason=="slip"),"lock displacement was reset or attributed to another target");
                jaws.Begin(step,grip,true);
                hints.BeginStep(step,true,true);
                for(int id=310;id<=311;id++)
                {
                    var state=states[id-310];
                    state.Step(new Observation{FixedStep=step,Fresh=true,ToolSide=side,Depth=0,
                        Owner=expected==id?3:0,Bound=expected==id || id==neighbor && occupied},16,_=>{});
                    for(int zone=6;zone<=7;zone++)
                    {
                        var patch=jaws.Sample(side,id,tool,zone,state,Tip(zone),.0001f,pair.SlipFor(id));
                        var status=hints.Observe(step,patch);
                        Expect((status==PatchStatus.Sliding)==(step==15 && id==neighbor),
                               "wrong target received sliding cue");
                        Expect((status==PatchStatus.Drop)==(step==6 && id==original || step==16 && id==neighbor),
                               "wrong target received loss cue");
                    }
                }
            }
            Expect(states[0].Drops==1 && states[1].Drops==1,"double-counted loss after switch");
            hints.Stop();
            cases++;
        }
        Console.WriteLine($"PASS {cases} target changes with competing claims and independent slip histories");

        foreach(string fault in new[]{"gap","hand","joint","face","batch","invalid","opening","stale"})
        {
            var tracker=new JawSlip();
            var pair=new Pair{Left=310,Right=310,LeftDot=1,RightDot=1,
                              Grip=new HandleGrip(1,9),Fresh=true,HasTipBatch=true};
            tracker.Measure(1,0,ref pair,0,0,0);
            Expect(!pair.SlipFor(310).HasValue,"first approach has no measured slip");
            tracker.Measure(2,0,ref pair,0,0,0);
            Expect(pair.SlipFor(310)==0,"measured zero became missing");
            if(fault=="hand") pair.Grip=new HandleGrip(2,9);
            if(fault=="joint") pair.Grip=new HandleGrip(1,10);
            if(fault=="face") pair.LeftDot=.74f;
            if(fault=="batch") pair.HasTipBatch=false;
            if(fault=="opening") pair.HandleOpening=true;
            if(fault=="stale") pair.Fresh=false;
            tracker.Measure(fault=="gap"?4:3,310,ref pair,fault=="invalid"?float.NaN:.01f,0,0);
            Expect(!pair.SlipFor(310).HasValue && !pair.FirstPair,"stale grip or missing sample "+fault);
        }
    }
}
