using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static int RecoveredHandLoss(string root)
    {
        int missed=0, cases=0;
        foreach(int side in new[]{1,2})
        foreach(int zone in new[]{0,4,5})
        foreach(int gap in new[]{1,8,9,18})
        foreach(bool swap in new[]{false,true})
        foreach(bool measured in new[]{false,true})
        {
            var trace=new Trace("test",17,"hand-loss","Fake",.02f,"fixture",1);
            var hints=new HintObserver(trace,FeedbackMode.Fake,.02f);
            var state=new Transfer();
            var edges=new System.Collections.Generic.List<string>();
            void Apply(int step,int owner)
            {
                edges.Clear();
                state.Step(new Observation{FixedStep=step,Owner=owner,Fresh=true,Bound=owner!=0},16,edges.Add);
                foreach(string edge in edges) trace.ObjectEvent(step,edge,state,side,101,0,0,0,0);
            }
            var patch=new PatchSample{Id=101,Zone=zone,Side=side,Held=true,Gap=0};
            for(int t=1;t<=3;t++)
            {
                Apply(t,side);
                hints.Observe(t,patch);
            }
            int tick=4+gap;
            Apply(tick,swap?3-side:0);
            int prior=trace.Sequence;
            Expect(state.DroppedBy(side,false) && !state.DroppedBy(3-side,false),"wrong gap actor");
            patch.Held=false;
            patch.Dropped=state.DroppedBy(side,false);
            // Current contact cannot establish the strength of an unseen loss.
            patch.Gap=measured?.0005f:null;
            patch.X=.1f; patch.Slip=.002f;
            if(hints.Observe(tick,patch)!=PatchStatus.Drop || hints.Receipts[side-1]!="no_data" ||
               hints.LastHint[side-1]!="drop  #101" || trace.Sequence!=prior+1) missed++;
            hints.Observe(tick,patch);
            patch.Zone=1;
            Expect(hints.Observe(tick,patch)!=PatchStatus.Drop,"loss without prior zone hold");
            patch.Zone=zone; patch.Gap=null; patch.Dropped=false;
            hints.Observe(tick+1,patch);
            Expect(hints.AcceptedCount==1 && trace.Sequence<=prior+1,"repeated loss or false request");
            hints.Stop();
            trace.ObjectSummary(tick+1,101,0,state);
            trace.Finish(tick+1,TrialStop.Manual);
            if(root!=null) trace.Export(Path.Combine(root,"hand-loss"));
            cases++;
        }
        Console.WriteLine($"Hand gap cases={cases} missing loss cues={missed}");
        return missed;
    }

    static void MultiContact(string path=null,string root=null)
    {
        int losses=RecoveredHandLoss(root);
        using var rows=new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        rows.WriteLine("source,hz,step_delta,side,tool,swap,reverse,mode,tracking_loss,requests,summary,receipt");
        int cases=0, wrong=0, commands=0;
        foreach(int hz in new[]{50,100})
        foreach(int offset in new[]{-1,0,1})
        foreach(int side in new[]{1,2})
        foreach(int tool in new[]{0,301,302})
        foreach(bool swap in new[]{false,true})
        foreach(bool reverse in new[]{false,true})
        foreach(var mode in new[]{FeedbackMode.Off,FeedbackMode.Visual,FeedbackMode.Fake,FeedbackMode.Unsupported})
        foreach(bool stop in new[]{false,true})
        {
            double dt=1f/hz;
            int delta=hz*180/1000+offset, end=3+delta, active=swap?3-side:side;
            int id=tool==0?101:310;
            var trace=new Trace("test",17,"multi",mode.ToString(),dt,"fixture");
            var hints=new HintObserver(trace,mode,dt);
            var jaws=new JawFeedback();
            var state=new Transfer();
            void Observe(int tick,bool again)
            {
                int hand=again?active:side;
                if(!hints.BeginStep(tick,!stop || tick!=end || hand==1,!stop || tick!=end || hand==2)) return;
                jaws.Begin(tick,new HandleGrip(hand,again?21:11),true);
                for(int i=0;i<2;i++)
                {
                    int item=reverse?1-i:i;
                    if(!again && item!=0) continue;
                    if(tool!=0)
                    {
                        // On recovery each working face sees a different prop.
                        var p=jaws.Sample(hand,id+item,tool,6+item,state,id+item,0,null);
                        hints.Observe(tick,p);
                    }
                    else
                    {
                        // Two patches per object. A second patch's cooldown
                        // must not erase the first patch's actual receipt.
                        for(int j=0;j<2;j++)
                            hints.Observe(tick,new PatchSample{Side=hand,Id=id+item,Zone=j==0?item:5-item,Gap=0});
                    }
                }
            }
            if(tool==0) Observe(2,false);
            else { Observe(1,false); Observe(2,false); }
            Observe(3,false);
            if(tool!=0) Observe(end-2,true);
            Observe(end-1,true);
            int before=hints.AcceptedCount;
            Observe(end,true);
            int requests=hints.AcceptedCount-before;
            bool ready=swap || offset>=0;
            bool enabled=mode==FeedbackMode.Fake || mode==FeedbackMode.Unsupported;
            if(requests!=(stop || !enabled?0:ready?2:1)) commands++;
            if(!stop && mode!=FeedbackMode.Off)
            {
                string receipt=mode==FeedbackMode.Fake?"simulated":mode==FeedbackMode.Visual?"visual":"unsupported";
                int selected=ready || mode==FeedbackMode.Visual?id:id+1;
                if(hints.LastHint[active-1]!="first  #"+selected || hints.Receipts[active-1]!=receipt) wrong++;
            }
            string summary=stop || mode==FeedbackMode.Off?"":hints.LastHint[active-1];
            string receiptAtContact=stop || mode==FeedbackMode.Off?"":hints.Receipts[active-1];
            rows.WriteLine($"synthetic,{hz},{delta},{side},{tool},{swap},{reverse},{mode},{stop},{requests},{summary},{receiptAtContact}");
            if(stop)
            {
                Observe(end+1,true);
                Expect(!hints.BeginStep(end+2,true,true) && hints.AcceptedCount==before,"replayed after stop");
            }
            hints.Stop();
            cases++;
        }
        Expect(losses+wrong+commands==0,$"multi cases={cases} incorrect summaries={wrong} wrong request counts={commands}");
        if(path!=null) File.WriteAllText(path,rows.ToString());
        Console.WriteLine($"PASS {cases} multi-contact cooldown, handoff, read order and stop cases");
    }
}
