using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void SlipChecks(string[] args)
    {
        foreach(int hz in new[]{50,90,100})
        foreach(int side in new[]{1,2})
        foreach(bool fine in new[]{false,true})
        {
            float dt=1f/hz;
            var grip=new HandleGrip(side,35);
            var trend=new SlipTrend();
            for(int j=1;j<=200;j++)
                Expect(!trend.Observe(j,dt,310,grip,j%2==1?.0012f:.0011f),"alternating jitter warned");
            Expect(!trend.Observe(201,dt,310,grip,.00135f),"one rising interval warned");
            Expect(trend.Observe(202,dt,310,grip,.0015f) && trend.Warning && trend.Speed>0,"early slip not detected");
            Expect(!trend.Observe(203,dt,310,grip,.0019f) && trend.Warning,"repeat warning");
            Expect(!trend.Observe(204,dt,310,grip,.0006f) && !trend.Warning,"hysteresis failed");
            trend.Observe(205,dt,310,grip,.001f);
            Expect(!trend.Observe(206,dt,311,grip,.0015f) && !trend.Speed.HasValue,"new target inherited warning");
            Expect(!trend.Observe(208,dt,311,grip,.002f) && !trend.Speed.HasValue,"sample gap");
            Expect(!trend.Observe(209,dt,311,new HandleGrip(side,36),.0022f) && !trend.Speed.HasValue,"rebind");
            Expect(!trend.Observe(210,dt,311,grip,float.NaN) && !trend.Speed.HasValue,"bad slip");
            if(args.Length==0) continue;
            int tool=fine?302:301;
            var log=new Trace(args.Length>1?args[1]:"test",17,"drift","Off",dt,"fixture",2,tool);
            var spec=new ToolSpec(fine);
            var pair=new Pair{Left=310,Right=310,LeftDot=1,RightDot=1,HasTipBatch=true,
                Gap=spec.Min,Distance=spec.Span,Grip=grip,Fresh=true};
            var clamp=new Clamp();
            var state=new Transfer();
            var events=new System.Collections.Generic.List<string>();
            for(int k=1;k<=10;k++)
            {
                void Edge(string name,int id,string reason,bool valid=true) =>
                    log.ToolEvent(k,name,side,id,tool,valid,pair,clamp.Target,reason);
                if(k==1) Edge("tool_grab",0,"grip");
                pair.Pinching=k>=2;
                pair.Slip=k<=4?0:(k-4)*.00055f;
                int prior=clamp.Target;
                clamp.Tick(pair,spec);
                bool held=clamp.Target==310;
                if(held && prior==0) Edge("clamp",310,"opposed");
                if(trend.Observe(k,dt,clamp.Target,grip,pair.Slip)) Edge("slip_warning",310,"rising_slip");
                if(!held && prior!=0) Edge("lost",310,clamp.Reason,false);
                events.Clear();
                state.Step(new Observation{FixedStep=k,Fresh=true,Owner=held?3:0,Bound=held,ToolSide=side},16,events.Add);
                foreach(var kind in events) log.ObjectEvent(k,kind,state,side,310,tool,0,0,0);
                if(k==10) Edge("reset",0,"reset");
            }
            Expect(state.Drops==1 && !state.Scored && !trend.Warning,"warning cannot postpone hard drop");
            log.ObjectSummary(10,tool,tool,new Transfer());
            log.ObjectSummary(10,310,tool,state);
            log.Finish(10,TrialStop.Manual);
            log.Export(Path.Combine(args[0],"drift"));
        }
    }

    // Each letter is one synthetic host observation. No device input.
    static string Replay(string actions,bool fine,int hz)
    {
        var spec=new ToolSpec(fine);
        var clamp=new Clamp();
        var input=new JawControl();
        var grip=new HandleGrip(1,9);
        var trend=new SlipTrend();
        int tick=0, id=310, run=0, lastId=0, blocked=0;
        bool requiresPress=true;
        foreach(char action in actions)
        {
            if(action=='z') { input.Reset(); clamp.Reset(); trend=default; tick=run=blocked=0; requiresPress=true; continue; }
            if(action=='u') grip=new HandleGrip(3-grip.Side,grip.Joint+1);
            if(action=='a') id=621-id;
            bool fresh=action!='t', opening=action=='h';
            bool hidden=action=='v' || action=='k' || action=='j';
            // q re-closes between observations, j does so during a hidden
            // claim, y stays above the opening threshold throughout.
            bool restart=false;
            if(action=='q' || action=='j' || action=='y')
            {
                bool wasClosed=input.Pinching;
                input.BeginGesture(grip.Side);
                if(input.TrySet(grip.Side,action=='y'?.901f:0) && input.TrySet(grip.Side,1))
                {
                    requiresPress=false;
                    restart=wasClosed && action!='y' && clamp.Target==0;
                    if(restart) run=blocked=0;
                }
            }
            if(action=='p' || action=='k') { input.BeginGesture(grip.Side); if(input.TrySet(grip.Side,1)) requiresPress=false; }
            if(action=='o') { input.BeginGesture(grip.Side); input.TrySet(grip.Side,0); requiresPress=true; }
            tick+=action=='g'?2:1;
            bool valid=clamp.ObserveInput(input,tick,grip,fresh,opening);
            int old=clamp.Target;
            var p=new Pair{Grip=grip,Fresh=fresh && (valid || opening),HandleOpening=opening,
                Left=hidden?0:id,Right=action=='x' || hidden?0:id,
                HasTipBatch=action!='n' && !hidden,Gap=spec.Min,Distance=spec.Span,
                LeftDot=1,RightDot=1,Slip=action=='s'?.004f:.0001f,
                Broken=action=='b' && old!=0,Pinching=input.Pinching};
            // 'v' hides both tips during a claim. 'k' also starts a closure.
            bool occupied=action=='r' || hidden;
            clamp.ObserveReservation(ref p,id,occupied);
            if(!p.Pinching) blocked=0;
            else if(occupied) blocked|=1<<(id-310);
            bool good=valid && p.HasTipBatch && !p.Broken && !p.Reserved && p.Left==p.Right && action!='s';
            run=good && p.Pinching?(lastId==id?run+1:1):0;
            lastId=id;
            clamp.Tick(p,spec);
            if(clamp.AwaitingOpen) { input.Cancel(); requiresPress=true; }
            if(restart && good && clamp.Dwell!=1) return "wrong dwell after rapid reclosure";
            if(clamp.Dwell>run) return "retained cancelled dwell";
            if(old!=0 && (!good || id!=old || !p.Pinching) && clamp.Target!=0) return "retained invalid target";
            if(clamp.Dwell>0 && (blocked & (1<<(id-310)))!=0) return "replayed contested closure";
            if(clamp.Target!=0 && (requiresPress || run<3 || clamp.Target!=id)) return "stale or premature clamp";
            if(clamp.Released!=0 && (clamp.Released!=old || !good || p.Pinching || id!=old || action!='o'))
                return "uncommanded release";
            if(old!=0 && good && id==old && action=='o' && clamp.Released!=old) return "missed release";
            if(trend.Observe(tick,1f/hz,clamp.Target,grip,p.Slip)) return "stationary drift";
        }
        return null;
    }

    static string Shrink(string sequence,Func<string,bool> fails)
    {
        for(int size=sequence.Length/2;size>=1;size/=2)
            for(int start=0;start+size<=sequence.Length;)
            {
                string shorter=sequence.Remove(start,size);
                if(fails(shorter)) sequence=shorter;
                else start++;
            }
        return sequence;
    }

    static void Stress(int seed,int count,string failures=null,bool claims=false,bool rapid=false)
    {
        if(count<1 || count>1000000) throw new ArgumentOutOfRangeException(nameof(count));
        Expect(Shrink("....ppx..",s=>s.Contains("px"))=="px","failure minimizer");
        var random=new Random(seed);
        const string original="..................ppppooxntburagshz";
        string alphabet=rapid?original+"vvkkqqjjy":claims?original+"vvkk":original;
        var steps=new char[128];
        int[] rates={50,90,100};
        for(int i=0;i<count;i++)
        {
            for(int j=0;j<steps.Length;j++) steps[j]=alphabet[random.Next(alphabet.Length)];
            string input=new string(steps);
            bool fine=i%2==0;
            int hz=rates[i%3];
            string error=Replay(input,fine,hz);
            if(error==null) continue;
            string minimal=Shrink(input,s=>Replay(s,fine,hz)==error);
            string info=$"{error} seed={seed} case={i} input={input} replay --replay {fine} {hz} {minimal}";
            if(failures!=null)
            {
                Directory.CreateDirectory(failures);
                File.WriteAllText(Path.Combine(failures,Guid.NewGuid().ToString("N")+".txt"),info);
            }
            throw new Exception(info);
        }
        Console.WriteLine($"PASS stress seed={seed} cases={count} steps={count*steps.Length} hiddenClaims={claims || rapid} rapid={rapid}");
    }
}
