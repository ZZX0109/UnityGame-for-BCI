using System;
using Neuralife.R6;
static class CoreChecks
{
    static void Compare(string[] args)
    {
        System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
        using var file=new System.IO.StreamReader(args[0]);
        using var output=new System.IO.StreamWriter(args[1]);
        var model=Causal.Read(file);var grip=new Pinch3();var arm=new VirtualElbow();
        string line;int actions=0;bool halted=false;
        while((line=file.ReadLine())!=null){
            var r=Causal.Parse(line,15);
            if(r[14]!=0){halted=true;model.Stop();grip.Stop();arm.Step(0,0,VirtualElbow.Mode.Need,false);}
            if(!halted){
                var row=new double[9];Array.Copy(r,row,9);model.Feed(row);
                if(r[0]%10==0)arm.Step(r[12],r[13],VirtualElbow.Mode.Need,true);
                if(r[0]%20==0)grip.Tick(.02,r[11]>0,true,0,r[9],0,0,r[10],0,0,false);
                actions++;
            }
            if(r[0]%10==0||r[14]!=0){
                output.WriteLine(string.Join(",",r[0],actions,model.Decision,grip.Y,grip.Held?1:0,arm.Angle,arm.Aid,arm.Positive)
                    +","+string.Join(",",model.Features)+","+string.Join(",",model.Scores));
            }
        }
    }
    static int passed;
    static void Verify(bool ok,string name)
    {
        if(!ok) throw new Exception(name);
        passed++;
    }
    public static void Main(string[] args)
    {
        if(args.Length==1&&args[0]=="rails"){
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            RailTrial trial=null;
            string input;
            Console.WriteLine("ready");
            while((input=Console.ReadLine())!=null){
                if(input=="new"||input=="pd")trial=new RailTrial(input=="new");
                else {
                    var a=Array.ConvertAll(input.Split(','),double.Parse);
                    if(a.Length!=14)throw new ArgumentException("sensor count");
                    var left=new RailTrial.Pad{X=a[0],H=a[1],Vx=a[2],Vh=a[3]};
                    var right=new RailTrial.Pad{X=a[4],H=a[5],Vx=a[6],Vh=a[7]};
                    if(!trial.End(new RailTrial.State{Left=left,Right=right,X=a[8],H=a[9],Y=a[10],
                        Thumb=a[11],Opposing=a[12],Support=a[13]}))throw new Exception("solver stream");
                }
                if(trial.Done){
                    Console.WriteLine(string.Join(",","end",trial.Passed?1:0,trial.Pilot.Reason,trial.Pilot.Release,
                        trial.Slip,trial.Lag,trial.Moved,trial.Landing,trial.Stable,trial.Supported,trial.Open,trial.Dropped?1:0,trial.PadSlip));
                    continue;
                }
                if(!trial.Begin(out var f))throw new Exception("pilot "+trial.Pilot.Reason);
                Console.WriteLine(string.Join(",",trial.Tick,f.Lx,f.Lh,f.Rx,f.Rh,trial.TargetHeight,trial.Pilot.Release,trial.Pilot.Limit));
            }
            return;
        }
        if(args.Length==1&&args[0]=="transfer"){
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            TransferPilot ctl=null;
            var enc=new double[5];
            string input;
            Console.WriteLine("ready");
            while((input=Console.ReadLine())!=null){
                var r=Array.ConvertAll(input.Split(','),double.Parse);
                if(r.Length!=14)throw new ArgumentException("sample length");
                int k=(int)r[1];
                if(k==0)ctl=new TransferPilot((TransferPilot.Policy)r[0]);
                Array.Copy(r,9,enc,0,5);
                var sample=new TransferPilot.Sample{
                    Stage=r[2],Z=r[3],Thumb=r[4],Opposing=r[5],Support=r[6],X=r[7],Y=r[8]};
                if(!ctl.Step(k,sample,enc))throw new Exception("controller halted "+ctl.Reason);
                Console.WriteLine(string.Join(",",k,ctl.Reason,ctl.AbortTick,ctl.Release,ctl.Lift,
                    ctl.Limit,ctl.Trim,ctl.Pads[0],ctl.Pads[1],ctl.Pads[2],ctl.Pads[3],ctl.Pads[4]));
            }
            return;
        }
        if(args.Length==3 && args[0]=="fingers"){
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            using var output=new System.IO.StreamWriter(args[2]);
            FingerPilot sim=null;
            foreach(var line in System.IO.File.ReadLines(args[1])){
                var r=Array.ConvertAll(line.Split(','),double.Parse);
                if(r[1]==0)sim=new FingerPilot((FingerPilot.Aid)r[2],r[3]);
                if(sim.End)continue;
                sim.Step(r[4],r[5],r[6]>0);
                var b=sim.Body;
                output.WriteLine(string.Join(",",r[0],r[1],sim.Hint,b.Phase,b.Owner,b.Reason,sim.Passed?1:0,
                    b.Position.X,b.Position.Y,b.Position.Z,b.X.X,b.X.Y,b.X.Z,b.Y.X,b.Y.Y,b.Y.Z,b.Z.X,b.Z.Y,b.Z.Z,
                    b.Slip*1000,b.Count,b.Residual,sim.Wrist,sim.Angles[0],sim.Angles[1],sim.Angles[2],sim.Angles[3],
                    sim.Cost,sim.Peak,sim.Support?1:0));
                if(sim.End){
                    var point=b.Position;int ticks=b.Steps;
                    sim.Step(1,0);sim.Step(1,0,false,false);
                    if(ticks!=b.Steps||(point-b.Position).Length>0)throw new Exception("roll after terminal");
                }
            }
            return;
        }
        if(args.Length==3 && args[0]=="pilot"){
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            using var output=new System.IO.StreamWriter(args[2]);
            foreach(var line in System.IO.File.ReadLines(args[1])){
                var r=Array.ConvertAll(line.Split(','),double.Parse);
                var tool=new ToolPilot(r[1]>0,(ToolPilot.Aid)r[2],(int)r[3],r[4],r[5],r[6],r[7],r[8],r[9],r[10]);
                var g=tool.Gauge;
                for(int k=0;k<180;k++){
                    tool.Step(!(r[11]==1&&k==5), r[11]!=2, r[11]!=3&&!(r[11]==4&&k==14),r[11]==5,r[11]==6);
                    output.WriteLine(string.Join(",",r[0],k,tool.Stage,g.Sensor,tool.Retries,tool.Reason,tool.Passed?1:0,
                        g.Error.X,g.Error.Y,g.Depth,g.Tilt,tool.Roll,g.Angle,g.Feed,tool.Move.X,tool.Move.Y,tool.Move.Z,
                        tool.Spin.X,tool.Spin.Y,tool.Spin.Z,tool.Cost,tool.Angular,tool.Hint.X,tool.Hint.Y,
                        tool.Center.X,tool.Center.Y,tool.Center.Z,tool.X.X,tool.X.Y,tool.X.Z,tool.Y.X,tool.Y.Y,tool.Y.Z,
                        tool.Z.X,tool.Z.Y,tool.Z.Z));
                    if(tool.End)break;
                }
                var point=tool.Center;int ticks=tool.Steps;
                for(int k=0;k<4;k++)tool.Step();
                if(!tool.End||ticks!=tool.Steps||(point-tool.Center).Length>0)throw new Exception("post-stop tool motion");
            }
            return;
        }
        if(args.Length==3 && args[0]=="pages"){
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            using var output=new System.IO.StreamWriter(args[2]);
            foreach(var line in System.IO.File.ReadLines(args[1])){
                var r=Array.ConvertAll(line.Split(','),double.Parse);
                var pages=new PagePair(r[1],r[2],r[3],r[4],r[5],r[6]>0);
                for(int k=0;k<85;k++){
                    pages.Step(k!=r[7]);
                    output.Write(string.Join(",",r[0],k,pages.Steps,pages.Stopped?1:0,pages.UpperCaught,
                        pages.LowerCaught,pages.Pins,pages.Retries,pages.DoubleTurn?1:0,pages.Passed?1:0,pages.Peak));
                    foreach(var layer in new[]{pages.Upper,pages.Lower})
                        foreach(var q in layer)output.Write(","+q.X+","+q.Y+","+q.Z);
                    output.WriteLine();
                }
            }
            return;
        }
        if(args.Length==3 && args[0]=="fixture3"){
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            using var output=new System.IO.StreamWriter(args[2]);
            KeyGauge gauge=null;ButtonCloth aperture=null;
            foreach(var line in System.IO.File.ReadLines(args[1])){
                var r=Array.ConvertAll(line.Split(','),double.Parse);
                if(r[1]==0){gauge=new KeyGauge();aperture=new ButtonCloth();}
                if(r[2]==0){
                    aperture.Step(r[3]>0,r[4]>0,r[5]>0,r[6],r[7]>0);
                    output.Write(string.Join(",",r[0],r[1],aperture.Steps,aperture.Reason,aperture.Shift,aperture.Strain,aperture.Peak));
                    for(int i=0;i<24;i++){
                        var q=aperture.Points[i];output.Write(","+q.X+","+q.Y+","+q.Z);
                    }
                    output.WriteLine();
                }else{
                    var tip=new DPoint(r[3],r[4],r[5]);
                    var direction=new DPoint(Math.Sin(r[6]),0,Math.Cos(r[6]));
                    string sensed=gauge.Sense(tip,direction,r[7],r[8]>0,r[9]>0);
                    output.WriteLine(string.Join(",",r[0],r[1],sensed,gauge.Passed?1:0,gauge.Angle,gauge.Peak,gauge.Intrusion));
                }
            }
            return;
        }
        if(args.Length==3 && args[0]=="fold"){
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            using var output=new System.IO.StreamWriter(args[2]);
            FoldDynamics fold=null;
            foreach(var line in System.IO.File.ReadLines(args[1])){
                var r=Array.ConvertAll(line.Split(','),double.Parse);
                if(r[1]==0)fold=new FoldDynamics((int)r[2],r.Length>10?(int)r[10]:7);
                fold.Step(r[3],r[4]>0,r[5]>0,(int)r[6],r[7],r[8]>0,r[9]);
                output.Write(string.Join(",",r[0],r[1],fold.Steps,fold.Stopped?1:0,fold.Depth,fold.Stretch,fold.Overlap));
                foreach(var jawItem in fold.Pads)
                    output.Write(","+string.Join(",",jawItem.Closed?1:0,jawItem.Contacts,jawItem.Center.X,jawItem.Center.Y,jawItem.Center.Z,jawItem.Force.X,jawItem.Force.Y,jawItem.Force.Z));
                foreach(var q in fold.Points)output.Write(","+q.X+","+q.Y+","+q.Z);
                output.WriteLine();
            }
            return;
        }
        if(args.Length==3 && args[0]=="body"){
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            using var output=new System.IO.StreamWriter(args[2]);
            ContactBody model=null;
            var points=new DPoint[26];
            foreach(var line in System.IO.File.ReadLines(args[1])){
                var r=Array.ConvertAll(line.Split(','),double.Parse);
                if(r[1]==0)model=new ContactBody(new[]{"key","cup","box"}[(int)r[2]],r[3],r[4],r[5],r[6]!=0,
                    new DPoint(r[7],0,r[8]),r[9],r[10]!=0);
                for(int i=0;i<26;i++)points[i]=new DPoint(r[18+3*i],r[19+3*i],r[20+3*i]);
                model.Tick(r[6]==0?points:null,r[6]!=0?points:null,r[11],r[11],r[12]!=0,r[13]!=0,
                           new DPoint(r[14],r[15],r[16]),r[17]!=0);
                output.Write(string.Join(",",r[0],r[1],model.Phase,model.Owner,model.Reason,model.Count,
                    model.Steps,model.Supported?1:0,model.Slip,model.Residual,model.Margin));
                foreach(var value in new[]{model.Position,model.X,model.Y,model.Z,model.Velocity,model.Spin})
                    output.Write(","+value.X+","+value.Y+","+value.Z);
                for(int i=0;i<model.Count;i++){
                    var c=model.Graph[i];
                    output.Write(","+string.Join(",",c.Index,c.Force.X,c.Force.Y,c.Force.Z,c.Gap,c.Age));
                }
                output.WriteLine();
            }
            return;
        }
        if(args.Length==3 && args[0]=="reach"){
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
            using var output=new System.IO.StreamWriter(args[2]);
            int caseId=0;
            foreach(string line in System.IO.File.ReadLines(args[1])){
                var r=Causal.Parse(line,7);
                var reach=new CoupledReach((CoupledReach.Policy)(int)r[0],(int)r[1],r[2],r[3],r[4],r[5],r[6]);
                for(int k=0;k<=300;k++){
                    reach.Step();
                    if(reach.Stopped)throw new Exception(reach.Reason);
                    output.WriteLine(string.Join(",",caseId,k,reach.Shoulder,reach.Elbow,reach.ShoulderAid,
                                      reach.ElbowAid,reach.Positive,reach.Negative,reach.AxisMm,reach.ErrorMm));
                }
                caseId++;
            }
            return;
        }
        if(args.Length==1){
            using var recording=new System.IO.StreamReader(args[0]);
            var decoder=Causal.Read(recording);
            string line;int count=0,accepted=0;double next=-1;
            while((line=recording.ReadLine())!=null){
                decoder.Feed(Causal.Parse(line,9));
                if(decoder.Stopped){Console.WriteLine("stop at "+count);break;}
                count++;
                if(next>0&&decoder.Due!=next&&decoder.Decision==2)accepted++;
                next=decoder.Due;
            }
            Console.WriteLine($"local rows {count} fist windows {accepted}");
            if(count<200||decoder.Stopped)throw new Exception("incomplete recording");
            return;
        }
        if(args.Length>0){Compare(args);return;}
        {
            var rail=new RailTrial();
            Verify(rail.Begin(out _)&&!rail.Begin(out _)&&rail.Pilot.Halted&&!rail.Passed,"no stale solve");
            rail=new RailTrial();
            Verify(rail.Begin(out _)&&!rail.End(new RailTrial.State{Thumb=double.NaN})&&rail.Done,"bad reaction");
            rail=new RailTrial();
            Verify(!rail.End(default)&&!rail.Begin(out _),"out of order");
            rail=new RailTrial();rail.Stop();
            Verify(!rail.Begin(out var off)&&off.Lx==0&&off.Rh==0,"rail stop");
        }
        foreach(var policy in new[]{TransferPilot.Policy.Braked,TransferPilot.Policy.Early,TransferPilot.Policy.Rim}){
            var load=new TransferPilot(policy);
            var enc=new double[5];
            var sample=new TransferPilot.Sample{Support=2.4};
            for(int i=0;i<10;i++)load.Step(i,sample,enc);
            Verify(!load.Step(11,sample,enc)&&load.Halted&&load.Limit==0&&!load.Step(10,sample,enc),"transfer clock");
            load=new TransferPilot(policy);
            enc[2]=double.NaN;
            Verify(!load.Step(0,sample,enc)&&load.Reason=="encoder"&&load.Limit==0,"encoder stop");
            enc[2]=0;load=new TransferPilot(policy);
            for(int k=0;k<264;k++)load.Step(k,default,enc);
            Verify(load.Reason=="no_opposition"&&load.Release<0&&!load.Step(264,default,enc),"unsupported release");
            load=new TransferPilot(policy);
            for(int k=0;k<70;k++)load.Step(k,k<67?default:sample,enc);
            Verify(load.Release==69&&load.Reason=="no_opposition","support dwell");
            load.Stop();
            Verify(!load.Step(70,sample,enc)&&load.Trim==0&&load.Limit==0&&load.Lift==0,"explicit transfer stop");
        }
        foreach(var mode in new[]{FingerPilot.Aid.Manual,FingerPilot.Aid.Hint,FingerPilot.Aid.Plan}){
            var fp=new FingerPilot(mode,-40);
            for(int k=0;k<94;k++)fp.Step(k>=15&&k<45?.9:0,0);
            Verify(fp.End&&fp.Body.Steps==94&&fp.Peak<=2&&fp.Cost<=50&&
                (mode==FingerPilot.Aid.Plan?fp.Passed&&fp.Cost>0:fp.Cost==0&&!fp.Passed),"legible roll assistance");
            fp=new FingerPilot(mode,-36);
            fp.Step(0,0);fp.Step(0,double.NaN);fp.Step(.9,0);
            Verify(fp.Body.Stopped&&fp.Body.Owner==""&&fp.Body.Count==0&&fp.Body.Steps==1&&fp.Cost==0,"invalid roll input");
        }
        foreach(bool driver in new[]{false,true}){
            foreach(int side in new[]{-1,1}){
                var run=new ToolPilot(driver,ToolPilot.Aid.Bounded,side,1,.018,.07,-26,2,3,.0002);
                var hint=new ToolPilot(driver,ToolPilot.Aid.Hint,side,1,.018,.07,-26,2,3,.0002);
                for(int i=0;i<190;i++){run.Step();hint.Step();}
                Verify(run.Passed&&run.Retries==2&&run.Cost<=.01600001&&(driver?
                    run.Gauge.Feed>=.002:run.Gauge.Withdrawn),"pivot and socket");
                Verify(!hint.Passed&&hint.Reason=="retry_limit"&&hint.Cost==0&&hint.Angular==0,"no hidden hint correction");
                var stop=new ToolPilot(driver,ToolPilot.Aid.Bounded,side,1,0,.07,-26,0,0,0);
                for(int i=0;i<15;i++)stop.Step();
                var oldCenter=stop.Center;stop.Step(false);stop.Step();
                Verify(stop.Reason=="tracking"&&stop.Move.Length+stop.Spin.Length==0&&
                    (oldCenter-stop.Center).Length==0&&!stop.Passed,"latch on loss");
            }
        }
        foreach(int hz in new[]{30,60,90,120}){
            var clock=new LabClock();int events=0;
            for(int k=0;k<hz*3;k++)clock.Pump(1.0/hz,()=>{if(++events==231)clock.Stop();});
            Verify(events==231&&clock.Stopped,"render clock");
            clock=new LabClock();clock.Pump(.26,()=>events++);
            Verify(clock.Stopped&&events==231,"overrun");
        }
        var sampleWeights=new double[7][];
        var sampleScale=new double[24];
        for(int i=0;i<7;i++)sampleWeights[i]=new double[25];
        sampleWeights[1][24]=4;
        for(int i=0;i<24;i++)sampleScale[i]=1;
        var causal=new Causal(new double[24],sampleScale,sampleWeights,new[]{.32,.27,1,.54});
        for(int n=0;n<260;n++){
            var channel=new double[9];channel[0]=n;
            for(int j=1;j<9;j++) channel[j]=Math.Sin(n+j);
            causal.Feed(channel);
        }
        Verify(causal.Decision==2,"A cohort gate");
        Verify(!causal.ConfirmedFist,"short pulse is not permission to move");
        for(int n=260;n<=450;n++){
            var inputRow=new double[9];inputRow[0]=n;
            for(int j=1;j<9;j++)inputRow[j]=Math.Sin(n+j);
            causal.Feed(inputRow);
        }
        Verify(causal.ConfirmedFist&&causal.Current(470),"sustained command");
        Verify(!causal.Current(471)&&!causal.ConfirmedFist&&causal.Stopped,"silent replay gap");
        causal.Feed(new double[9]);
        Verify(causal.Stopped&&causal.Decision==0,"A stale");
        var signal=new EmgWindow();
        var v=new double[8];
        for(int i=0;i<1500;i++)
        {
            for(int j=0;j<8;j++) v[j]=(i%2==0?-1:1)*(i<800?.00008:.00001);
            if (!signal.Feed(i,v)) throw new Exception("synthetic");
            if (i==799) Verify(signal.Closure>.9 && signal.Output.Hand.Aperture<.05,"A close");
        }
        Verify(signal.Closure<.01,"A release");
        Verify(!signal.Feed(1502,v) && !signal.Feed(1503,v),"A gap");
        var door=new Hinge();
        for(int i=0;i<9;i++) door.Move(true,false,true,20,.1f);
        Verify(!door.Unlocked && door.Angle==0,"B panel");
        for(int i=0;i<12;i++) door.Move(true,true,true,12,.1f);
        Verify(door.Unlocked && door.Angle>=45,"B open");
        var pad=new Compression();
        for(int i=0;i<30;i++)pad.Step(.02,.0002,true);
        Verify(pad.Y[12]<=.041,"C press");
        for(int i=0;i<80;i++)pad.Step(0,.0002,true);
        Verify(Math.Abs(pad.Y[12]-.06)<.004,"C release");
        foreach(Sheet.Kind kind in Enum.GetValues(typeof(Sheet.Kind)))
        {
            var grid=new Sheet(kind);
            float peak=0,pen=0;
            for(int i=0;i<85;i++)
            {
                if(!grid.Step(Math.Min(1,i/48f),i<52,1))throw new Exception("sheet "+kind);
                peak=Math.Max(peak,grid.Points[12].Y);
                pen=Math.Max(pen,grid.Penetration);
            }
            var corner=grid.Points[12];
            Console.WriteLine(kind+" corner "+corner+" peak "+peak+" post "+pen);
            Verify(!grid.Held && !grid.Stopped,"C release "+kind);
            if(kind==Sheet.Kind.Towel)Verify(peak>.06f && corner.Y<.012f,"C towel");
            if(kind==Sheet.Kind.Page)Verify(corner.X<-.06f && corner.Y<.012f,"C page");
            if(kind==Sheet.Kind.Rope)Verify(grid.LengthError()<=.1f && pen<=.003f && grid.Points[0].Z>.1f && grid.Points[8].Z<0,"C rope");
            grid=new Sheet(kind);grid.Step(0,true,1);
            Verify(!grid.Step(0,true,1,false) && !grid.Held && !grid.Step(0,true,1),"C loss "+kind);
        }
        var bounded=new VirtualElbow();
        for(int i=0;i<100;i++)bounded.Step(1.4,1.4,VirtualElbow.Mode.Bounded,true);
        Verify(!bounded.Stopped&&bounded.Positive<=10&&bounded.Positive>0,"F gated");
        bounded.Step(1.4,1.4,VirtualElbow.Mode.Bounded,false);
        Verify(bounded.Stopped&&bounded.Aid==0,"F revoke");
        foreach(var policy in new[]{CoupledReach.Policy.Trim,CoupledReach.Policy.Settle,CoupledReach.Policy.Fast}){
            var f=new CoupledReach(policy);
            for(int n=0;n<=300;n++)f.Step();
            Verify(f.Reached && f.Positive>0 && f.Positive<10 && f.Peak<=2,"coupled "+policy);
            f.Stop();f.Step();
            Verify(f.Stopped && f.ShoulderAid==0 && f.ElbowAid==0 && f.Samples==301,"coupled stop "+policy);
            f=new CoupledReach(policy,strength:0);
            for(int n=0;n<=300;n++)f.Step();
            Verify(f.Positive==0 && !f.Reached && f.ActiveMs==0,"no intent "+policy);
        }
        foreach(var fault in new[]{"jam","delay","sensor","invalid","axis"}){
            var f=new CoupledReach(CoupledReach.Policy.Trim,offset:fault=="axis"?.021:0);
            for(int n=0;n<70;n++)f.Step();
            f.Step(fault!="invalid",fault=="delay"?51:0,fault=="jam",fault=="sensor"?double.NaN:0);
            f.Step();
            Verify(f.Stopped && f.Samples<=70 && f.ShoulderAid==0 && f.ElbowAid==0,"coupled "+fault);
        }
        var linked=new KeySequence(new CoupledReach(CoupledReach.Policy.Trim));
        for(int n=0;n<1401&&!linked.End;n++)
            linked.Tick(linked.Stage!="reach"&&linked.Stage!="open",true,true,true,true,false);
        Verify(linked.Stage=="done"&&linked.Turned&&linked.Work>0&&linked.Reach.ErrorMm<=35&&
               linked.Reach.ShoulderAid==0&&!linked.Body.Held,"coupled interaction "+linked.Reason);
        linked=new KeySequence(new CoupledReach(CoupledReach.Policy.Trim));
        for(int k=0;k<75;k++)linked.Tick(false,true,true,true,true,false);
        linked.Tick(false,true,true,true,true,false,true);
        Verify(linked.End&&linked.Reason=="cancel"&&linked.Reach.ElbowAid==0&&linked.Reach.ShoulderAid==0,"coupled interrupt");
        var seq=new KeySequence();
        for(int n=0;n<1401&&!seq.End;n++)
            seq.Tick(seq.Stage!="reach"&&seq.Stage!="open",true,true,true,true,false);
        Verify(seq.Stage=="done"&&seq.Turned&&!seq.Body.Held,"X05 "+seq.Stage+seq.Reason);
        seq=new KeySequence();
        seq.Tick(true,true,true,true,true,false);
        Verify(seq.End&&seq.Reason=="early closure","X05 early");
        var eye=new Eyelet();
        for(int k=0;k<55;k++)eye.Tick(true,true,true,0);
        Verify(eye.AtPlane&&!eye.Crossed,"X03 partial");
        for(int k=0;k<20;k++)eye.Tick(true,true,true,0);
        Verify(eye.Crossed,"X03 through");
        eye=new Eyelet();
        for(int k=0;k<100;k++)eye.Tick(true,true,true,.03);
        Verify(!eye.Crossed&&eye.Blocked,"X03 no bypass");
        var fix=new Fixture(Fixture.Tool.Key,.018);
        for(int i=0;i<150;i++)fix.Step(true,true,true,true,true);
        Verify(fix.Turned&&fix.Retries==2,"key retry");
        fix.Step(true,true,false,false,false);
        Verify(!fix.Done&&fix.Depth>=.02,"return before extraction");
        for(int i=0;i<100;i++)fix.Step(true,true,true,false,false);
        for(int i=0;i<50;i++)fix.Step(true,true,false,false,false);
        Verify(fix.Done,"return and extract");
        var lost=new Fixture(Fixture.Tool.Key,0);
        for(int k=0;k<70;k++)lost.Step(true,true,true,true,false);
        lost.Step(false,true,false,false,false);
        Verify(lost.Stopped && lost.Depth>=.02,"no extraction on loss");
        foreach(bool pick in new[]{true,false}){
            var full=new KeySequence(new CoupledReach(CoupledReach.Policy.Trim),true);
            for(int i=0;i<1450&&!full.End;i++)
                full.Tick(full.Stage!="reach"&&full.Stage!="open",true,true,true,true,pick);
            Console.WriteLine($"3D pick={pick} {full.Stage} {full.Reason} {full.Count} {full.Body.Slip} {full.Contact.Angle} {full.Contact.Phase}");
            Verify(full.Stage=="done"&&full.Contact.Phase=="release"&&full.Turned!=pick&&(pick||full.Gauge.Passed),"3D key");
        }
        foreach(string fault in new[]{"thumb","off","cancel","drop"}){
            var full=new KeySequence(new CoupledReach(CoupledReach.Policy.Trim),true);
            for(int i=0;i<1450&&!full.End;i++){
                bool move=full.Stage=="move";
                full.Tick(full.Stage!="reach"&&full.Stage!="open"&&!(move&&fault=="drop"),
                    !(move&&fault=="thumb"),true,fault!="off",true,false,move&&fault=="cancel");
            }
            int count=full.Contact.Steps;
            full.Tick(true,true,true,true,true,false);
            Console.WriteLine($"3D fault={fault} {full.Stage} {full.Reason}");
            Verify(full.End&&!full.Turned&&full.Contact.Stopped&&full.Contact.Steps==count&&
              full.Reason==(fault=="off"?"retry limit":fault=="cancel"?"cancel":fault=="drop"?"dropped":"unconfirmed hold"),"3D "+fault);
        }
        var body=new ContactBody(reserve:true);
        var pads=new DPoint[26];
        body.Pads(pads,body.Position,0);
        for(int i=0;i<10;i++)body.Tick(pads);
        Verify(body.Owner=="R"&&body.Count==3&&body.Slip<.008,"contact equilibrium");
        body.Tick(pads,pads,transferLeft:true);
        Verify(body.Owner=="L","contact ownership");
        body.Tick(null,null,cancel:true);
        int frozen=body.Steps;
        body.Tick(pads);
        Verify(body.Stopped&&body.Count==0&&body.Steps==frozen&&body.Owner=="","abort latch");
        body=new ContactBody();
        body.Tick(new DPoint[25]);
        Verify(body.Reason=="tracking","joint shape");
        body=new ContactBody();
        body.Pads(pads,body.Position,0);
        pads[20].Z=double.NaN;
        body.Tick(pads);
        Verify(body.Reason=="tracking","nonfinite joint");
        foreach(int outage in new[]{0,1,5}){
            var sequence3=new KeySequence(new CoupledReach(CoupledReach.Policy.Trim),true){Tactile=true};
            int elapsed3=0;
            for(int i=0;i<1450&&!sequence3.End;i++){
                bool ok=sequence3.Stage!="move"||elapsed3++>=2*outage;
                sequence3.Tick(sequence3.Stage!="reach"&&sequence3.Stage!="open",ok,true,true,true,false);
            }
            Console.WriteLine($"3D recover={outage} {sequence3.Stage} {sequence3.Reason} {sequence3.Recoveries} {sequence3.Body.Slip} {sequence3.PeakRelief} {sequence3.StableRelease}");
            Verify(outage==5?sequence3.Reason!="":sequence3.Gauge.Passed&&sequence3.Stage=="done"&&sequence3.StableRelease>=4,"settle "+outage);
        }
        int referenceTick=0;
        foreach(int fps in new[]{30,72,90,120}){
            var trial3=new KeySequence(new CoupledReach(CoupledReach.Policy.Trim),true){Tactile=true};
            var time3=new LabClock();
            bool injected=false;
            for(int i=0;i<fps*14&&!trial3.End;i++)time3.Pump(1.0/fps,()=>{
                if(!injected&&trial3.Stage=="move"){trial3.InjectOneLoss();injected=true;}
                trial3.Tick(trial3.Stage!="reach"&&trial3.Stage!="open",true,true,true,true,false);
            });
            if(referenceTick==0)referenceTick=trial3.Count;
            Console.WriteLine($"clock {fps} Hz {trial3.Count} {trial3.Stage} slip {trial3.Body.Slip} free {trial3.FreeTravel}");
            Verify(trial3.Gauge.Passed&&trial3.Stage=="done"&&trial3.Recoveries==1&&trial3.Count==referenceTick&&
                trial3.FreeTravel>0&&trial3.Body.Slip<=.008,"clock parity "+fps);
        }
        var firstStages=new System.Collections.Generic.Dictionary<string,int>();
        var lastStages=new System.Collections.Generic.Dictionary<string,int>();
        var scenario3=new KeySequence(new CoupledReach(CoupledReach.Policy.Trim),true){Tactile=true};
        for(int k=0;k<1450&&!scenario3.End;k++){
            if(!firstStages.ContainsKey(scenario3.Stage))firstStages[scenario3.Stage]=k;
            lastStages[scenario3.Stage]=k;
            scenario3.Tick(scenario3.Stage!="reach"&&scenario3.Stage!="open",true,true,true,true,false);
        }
        Verify(scenario3.Stage=="done"&&firstStages.Count>=13,"3D phase inventory");
        foreach(var stamps in new[]{firstStages,lastStages})foreach(var item in stamps){
            var cut3=new KeySequence(new CoupledReach(CoupledReach.Policy.Trim),true){Tactile=true};
            for(int k=0;k<item.Value;k++)cut3.Tick(cut3.Stage!="reach"&&cut3.Stage!="open",true,true,true,true,false);
            int execution=cut3.Contact.Steps;
            cut3.Tick(true,true,true,true,true,false,true);
            cut3.Tick(true,true,true,true,true,false);
            Verify(cut3.End&&cut3.Reason=="cancel"&&cut3.Stage==item.Key&&cut3.Contact.Steps==execution&&cut3.Contact.Owner==""&&
                cut3.Reach.ShoulderAid==0&&cut3.Reach.ElbowAid==0,"3D cancel "+item.Key);
        }
        Console.WriteLine($"3D cancelled at both edges of {firstStages.Count} stages");
        var relief3=new KeySequence(null,true){Tactile=true,Stage="roll"};
        var samples3=new DPoint[26];
        relief3.Contact.Pads(samples3,relief3.Contact.Position,-Math.PI/5);
        samples3[4]+=relief3.Contact.X*.0008;
        for(int i=0;i<4;i++)relief3.Contact.Tick(samples3);
        relief3.UpdateRelief(true);
        Verify(Math.Abs(relief3.PeakRelief-.00005)<1e-10,"per-pad relief");
        var sensor=new KeyGauge();
        DPoint axis=new DPoint(0,0,1);
        Verify(sensor.Sense(new DPoint(.0051,0,.02),axis,0)=="blocked","radial interference");
        Verify(sensor.Sense(new DPoint(0,0,.02),axis,0)=="engaged","insert");
        sensor.Sense(new DPoint(0,0,.02),axis,10);
        Verify(sensor.Sense(new DPoint(0,0,.01),axis,10)=="extraction_lock","extraction");
        var ring=new ButtonCloth();
        for(int k=0;k<50;k++)ring.Step(true,true,true,.009);
        Verify(ring.Passed&&ring.Steps==49,"responsive rim "+ring.Reason);
        ring=new ButtonCloth();ring.Step(true,false,true,0);ring.Step(true,true,true,0);
        Verify(ring.Reason=="support_lost"&&ring.Steps==0,"ring interlock");
        var spread=PagePair.EdgeCase(false);
        for(int i=0;i<85;i++)spread.Step();
        Verify(!spread.Passed&&spread.DoubleTurn&&spread.LowerCaught==2,"lower page");
        spread=PagePair.EdgeCase(true);
        for(int i=0;i<86;i++)spread.Step();
        Verify(spread.Passed&&spread.Retries==2&&spread.Steps==85&&spread.Pins==0,"upper page");
        foreach(int lossAt in new[]{0,46,84}){
            spread=PagePair.EdgeCase(true);
            for(int i=0;i<85;i++)spread.Step(i!=lossAt);
            Verify(spread.Stopped&&!spread.Passed&&spread.Pins==0&&spread.Steps==lossAt,"page loss");
        }
        spread=new PagePair(double.NaN,0,.004,.002,.25,true);
        spread.Step();
        Verify(spread.Stopped&&spread.Steps==0&&spread.Pins==0,"invalid page input");
        foreach(int size in new[]{5,7,9}){
            var cloth=new FoldDynamics(4,size);
            Verify(cloth.Points.Length==size*size&&cloth.Size==size&&
                Math.Abs(cloth.Points[size*size-1].X-.2)<1e-9,"fold resolution");
            cloth.Step(0,true,true,2);cloth.Stop();cloth.Step(.1,true,true,2);
            Verify(cloth.Stopped&&cloth.Released&&cloth.Steps==1&&cloth.Pads[1].Contacts==0,"fold stop");
        }
        var towel=new FoldDynamics();
        for(int i=0;i<160;i++)towel.Step(Math.Min(1,i/90.0),i<100,i<100,2);
        Console.WriteLine($"3D towel steps {towel.Steps} overlap {towel.Overlap} peak {towel.Peak} stretch {towel.Stretch}");
        Verify(towel.Steps==160&&towel.Released&&towel.Overlap>.5&&towel.Peak<=.003&&towel.Stretch<=.1,"jaw fold");
        towel=new FoldDynamics();
        towel.Step(0,true,true,2);towel.Step(double.NaN,true,true,2);towel.Step(0,true,true,2);
        Verify(towel.Steps==1&&towel.Stopped&&towel.Released&&towel.Pads[0].Force.Length==0,"jaw loss");
        var p3=new Pinch3();
        for(int n=0;n<20;n++)p3.Tick(.01,true,true,0,.001*n,0,0,.1,0,0,true);
        Verify(p3.Held&&p3.Y>.019,"D independent lift");
        p3.Tick(.01,false,true,0,.02,0,0,0,0,0,true);
        Verify(!p3.Held&&p3.Aid==0,"D release");
        p3.Stop();p3.Tick(.01,true,true,0,0,0,0,0,0,0,true);
        Verify(p3.Count==21,"D stop");
        var key=new Roll(-60);
        for(int i=0;i<20;i++)key.Step(.031416f,-.031416f,true,.02f);
        Verify(Math.Abs(key.PalmDegrees)<1,"D roll");
        key.Step(0,0,false,.02f);
        Verify(key.Dropped,"D drop");
        var arm=new VirtualElbow();
        for(int i=0;i<120;i++)arm.Step(1.3,2.5,VirtualElbow.Mode.Need,true);
        Verify(arm.Positive>0 && arm.Angle>1,"F lift");
        arm.Step(1,2,VirtualElbow.Mode.Need,true,.03);
        Verify(arm.Stopped && arm.Aid==0 && arm.Speed==0,"F axis");
        Console.WriteLine(passed+" pure C# checks passed, Unity not invoked");
    }
}
