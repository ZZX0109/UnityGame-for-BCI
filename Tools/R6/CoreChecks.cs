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
