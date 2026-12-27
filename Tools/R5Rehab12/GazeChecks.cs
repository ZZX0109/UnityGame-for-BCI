using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Neuralife.Rehab;

static partial class Check
{
    static void GazeTests(string folder)
    {
        var r=new Random(504);
        var interrupted=new SearchStaircase();
        interrupted.Begin(0).Step("loss",1);
        Is(!interrupted.End() && interrupted.Excluded==1 && interrupted.Begin(1).Time==0,"manual new block");
        var staircase=new SearchStaircase();
        int visible=0,excluded=0,missed=0,notTouched=0;
        var n=new int[2];var absent=new int[2];
        var levels=new HashSet<int>();
        using var samples=new StreamWriter(Path.Combine(folder,"search.csv"));
        samples.WriteLine("block,id,level,body_deg,contrast,head_deg,eye_deg,visible,fix_ms,outcome");
        for(int i=0;i<600;i++)
        {
            int level=staircase.Level;levels.Add(level);
            var s=staircase.Begin(0);
            Is(s.Items.Sum(x=>x.Body)==0,"balanced");
            s.Step("show",1);
            foreach(var t in s.Items)
            {
                int side=t.Body<0?0:1;
                double head=(r.NextDouble()-.5)*12;
                double fault=r.NextDouble();
                t.Occluded=fault<.025;
                bool valid=fault<.025 || fault>.06;
                if(fault>.06 && fault<.08)head=-50*Math.Sign(t.Body);
                bool find=r.NextDouble()<1-.035*level-(side==0?.11:.02);
                double eye=find?t.Body-head:0;
                s.Sample(head,eye,valid,s.Time+r.Next(180,900));
                if(t.Fix>=0 && r.NextDouble()>.09)s.Step("touch",s.Time+100);
                int rate=t.Visible>0?1:0;
                if(rate==0)excluded++;
                else
                {
                    n[side]++;visible++;
                    if(t.Fix<0){absent[side]++;missed++;}
                    else if(!t.Complete)notTouched++;
                }
                string result=t.Status=="visible"?"miss":t.Status;
                string latency=t.Fix>=0?(t.Fix-t.Start).ToString():"";
                samples.WriteLine($"{i},{t.Id},{level},{t.Body},{t.Contrast:F1},{head:F2},{(valid?eye.ToString("F2"):"")},{rate},{latency},{result}");
                if(!s.Done)s.Step("skip",s.Time+20);
            }
            bool fit=staircase.End();
            Is(fit==s.Items.All(t=>t.Visible>0) && (fit || level==staircase.Level),"no learning from missing");
        }
        Is(levels.Count>2 && visible+excluded==2400 && missed>0 && notTouched>0,"search coverage");
        results["M04"]=new{items=2400,visible,excluded,missed,notTouched,levels=levels.Count,blocksUsed=staircase.Eligible,blocksExcluded=staircase.Excluded,
            left=new{visible=n[0],miss=absent[0]},right=new{visible=n[1],miss=absent[1]}};

        var words=new[]{"调整座椅","再试一次","是","否","请等一下","暂停","继续","谢谢","帮忙"};
        var board=new SpeechBoard();
        Is(board.Configure(words,600) && !board.Icons,"custom vocabulary");
        words[0]="换一个词";
        Is(board.Phrases[0]=="调整座椅" && !board.Json("s",1).Contains("座椅"),"phrases private");
        words[1]=words[0];
        Is(!board.Configure(words,600) && board.Phrases[0]=="调整座椅","reject duplicate");
        Is(DwellCalibration.Fit(null,null)==null && DwellCalibration.Fit(new int[7],new int[7])==null,"no fit");
        var groups=new List<object>();
        r=new Random(507);
        foreach(int shift in new[]{0,150,300})
        {
            int D(bool want)=>25*r.Next(want?18:6,want?37:23)+shift+(!want && r.Next(10)==0?250:0);
            int[] Train(bool want)=>Enumerable.Range(0,48).Select(_=>D(want)).ToArray();
            int threshold=DwellCalibration.Fit(Train(true),Train(false)).Value;
            int[] falseAlarm={0,0},omitted={0,0};
            for(int i=0;i<1000;i++)
            {
                bool intended=i%2==0;
                int hold=D(intended);
                for(int j=0;j<2;j++)
                {
                    var b=new SpeechBoard();b.Gate.EnterMs=j==0?500:threshold;
                    for(int t=0;t<=hold;t+=25)b.Gaze(0,t,true,"synthetic");
                    Is(b.Spoken==0 && b.Selected<0,"no unconfirmed submission");
                    if(!intended && b.Gate.Candidate>=0)falseAlarm[j]++;
                    if(intended && b.Gate.Candidate<0)omitted[j]++;
                }
            }
            groups.Add(new{shift,threshold,intended=500,incidental=500,
                fixedFalse=falseAlarm[0],calibratedFalse=falseAlarm[1],fixedMiss=omitted[0],calibratedMiss=omitted[1]});
        }
        results["M07"]=groups;
    }

    static void HomeTrials()
    {
        var rng=new Random(509);
        int accepted=0,canceled=0,stale=0,reconnected=0;
        for(int i=0;i<10000;i++)
        {
            var h=new Home();int device=rng.Next(3);bool value=rng.Next(2)==0;
            var d=h.Devices[device];
            Run(h,d.Name+(value?" on":" off"));
            int kind=i%10;
            if(kind!=0)h.Step("confirm",300);
            int session=h.Session,serial=h.Serial;
            int arrival=h.Issued+d.Latency+rng.Next(0,300);
            void Ack(int ms)=>h.Acknowledge(session,serial,device,value,ms);
            switch(kind)
            {
                case 0:break;
                case 1:h.Step("cancel",350);canceled++;break;
                case 2:h.Step("offline",350);h.Step("recover",360);reconnected++;break;
                case 3:h.Step("stop",350);break;
                case 4:h.Step("loss",350);break;
                case 5:arrival=1101;break;
                case 6:h.Step("confirm",arrival+1);stale++;break;
                case 7:h.Acknowledge(session,serial,(device+1)%3,value,arrival);break;
                case 8:h.Acknowledge(session-1,serial,device,value,arrival);break;
                case 9:h.Acknowledge(session,serial,device,!value,arrival);break;
            }
            Is(h.Executed==0,"premature");
            Ack(arrival);Ack(arrival);
            Is(h.Executed==(kind>=7?1:0) && (kind<7 || d.Value==value),"fault "+kind);
            if(kind==2)
            {
                Run(h,d.Name+" on confirm");
                Ack(h.Time+400);
                Is(h.Pending && h.Executed==0 && d.Value==null,"old session ignored");
                h.Step("tick",h.Time+400);
                Is(d.Value==true && h.Executed==1,"manual reissue");
            }
            else accepted+=h.Executed;
        }
        results["M09"]=new{trials=10000,accepted,canceled,stale,reconnected};
    }
}
