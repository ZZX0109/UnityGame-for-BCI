using System;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    // Step one is the first host observation after the new press.
    // Vary when the host releases the prop and when a jaw first sees it.
    static void Staggered(string path=null)
    {
        using var rows=new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        rows.WriteLine("source,tool,original_hand,incoming_hand,reverse_order,contact_gap,free_at,contact_at,target,rejected_at,reason,retry_at,acquired_at,losses");
        int cases=0, blocked=0;
        foreach(int side in new[]{1,2})
        foreach(bool fine in new[]{false,true})
        foreach(bool reverse in new[]{false,true})
        foreach(bool swap in new[]{false,true})
        foreach(int freeAt in new[]{1,2,3,4,5})
        foreach(int contactAt in new[]{1,2,3,4,5})
        foreach(string gap in new[]{"missing","empty","left","right"})
        foreach(bool neighbor in new[]{false,true})
        {
            string label=$"side={side} fine={fine} swap={swap} free={freeAt} touch={contactAt} gap={gap} neighbor={neighbor}";
            var clamp=new Clamp();
            var input=new JawControl();
            var spec=new ToolSpec(fine);
            var grip=new HandleGrip(side,42);
            int tick=0,losses=0,start=0;
            int? rejected=null,repress=null,acquired=null;
            string reason=null;
            void Press()
            {
                input.BeginGesture(grip.Side);
                Expect(input.TrySet(grip.Side,1),"fresh closure "+label);
            }
            void Step(int id,bool taken,bool contact)
            {
                clamp.ObserveInput(input,++tick,grip,true,false);
                var p=new Pair{Fresh=true,Grip=grip,Pinching=input.Pinching,HasTipBatch=contact || gap!="missing",
                    Left=contact || gap=="left"?id:0,Right=contact || gap=="right"?id:0,
                    LeftDot=1,RightDot=1,Gap=spec.Min,Distance=spec.Span};
                int old=clamp.Target;
                for(int n=0;n<2;n++)
                {
                    int prop=reverse?311-n:310+n;
                    clamp.ObserveReservation(ref p,prop,taken && prop==310);
                }
                clamp.Tick(p,spec);
                if(start>0)
                {
                    if(p.Pinching && clamp.AwaitingOpen)
                    {
                        rejected=tick-start;
                        reason=clamp.Reason;
                    }
                    if(old==0 && clamp.Target!=0) acquired=tick-start;
                }
                if(clamp.AwaitingOpen) input.Cancel();
                if(old!=0 && clamp.Target==0) losses++;
                Expect(clamp.Released==0,"unexpected release "+label);
            }
            Step(310,false,true);
            Press();
            for(int n=0;n<3;n++) Step(310,false,true);
            Expect(clamp.Target==310,"setup "+label);
            if(swap) grip=new HandleGrip(3-side,43);
            Step(310,true,false);
            Expect(clamp.Target==0 && losses==1 && !input.Pinching,"interruption "+label);
            // While the original prop stays occupied, both tips go out of view.
            Step(0,true,false);
            start=tick;
            Press();
            int next=neighbor?311:310;
            bool retry=!neighbor && freeAt>1;
            for(int n=1;n<=8;n++)
            {
                Step(next,n<freeAt,n>=contactAt);
                int expected=retry?0:Math.Max(0,n-contactAt+1);
                Expect(clamp.Dwell==expected && clamp.Target==(expected>=3?next:0),
                    "closure inherited or delayed at "+n+" "+label);
            }
            if(retry)
            {
                Expect(!input.Pinching && !input.TrySet(grip.Side,1),"drag survived "+label);
                Press();
                repress=tick-start+1;
                for(int n=1;n<=3;n++)
                {
                    Step(310,false,true);
                    Expect(clamp.Dwell==n && clamp.Target==(n==3?310:0),"fresh dwell "+label);
                }
                blocked++;
            }
            Expect(losses==1 && clamp.Target==next,"recovery "+label);
            rows.WriteLine($"synthetic,{(fine?302:301)},{side},{grip.Side},{reverse},{gap},{freeAt},{contactAt},{next},{rejected},{reason},{repress},{acquired},{losses}");
            cases++;
        }
        if(path!=null)
        {
            using var file=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write));
            file.Write(rows.ToString());
        }
        Console.WriteLine($"PASS {cases} staggered contacts, {blocked} blocked closures restarted, {cases-blocked} free approaches");
    }
}
