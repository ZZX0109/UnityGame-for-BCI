using System;
using Neuralife.R4Interaction;

partial class Check
{
    // Multiple accepted GUI changes can precede a single host observation.
    static void RapidJawChecks()
    {
        int cases=0;
        foreach(int side in new[]{1,2})
        foreach(bool fine in new[]{false,true})
        foreach(int before in new[]{0,1,2,3})
        foreach(string edit in new[]{"buttons","threshold","twice","noise","press","wrong_hand"})
        foreach(string sample in new[]{"free","owned","gap","other","swap","slip",
                                      "rebind","tracking","opening","skipped","duplicate","broken"})
        {
            var spec=new ToolSpec(fine);
            var clamp=new Clamp();
            var input=new JawControl();
            var grip=new HandleGrip(side,9);
            int tick=0;
            string label=$"{side} {fine} {before} {edit} {sample}";
            void Set(float value)
            {
                input.BeginGesture(side);
                Expect(input.TrySet(side,value),"input "+label);
                input.EndGesture();
            }
            void Step(string action="free")
            {
                if(action=="swap") grip=new HandleGrip(3-side,10);
                if(action=="rebind") grip=new HandleGrip(side,10);
                tick+=action=="skipped"?2:action=="duplicate"?0:1;
                bool opening=action=="opening";
                bool authorized=clamp.ObserveInput(input,tick,grip,action!="tracking",opening);
                int id=action=="gap" || action=="blind"?0:action=="other"?311:310;
                var p=new Pair{Fresh=authorized || opening,HandleOpening=opening,Broken=action=="broken",
                    Grip=grip,Pinching=input.Pinching,HasTipBatch=id!=0,
                    Left=id,Right=id,LeftDot=1,RightDot=1,Gap=spec.Min,Distance=spec.Span,
                    Slip=action=="slip"?.005f:0};
                clamp.ObserveReservation(ref p,310,action=="owned" || action=="blind");
                clamp.ObserveReservation(ref p,311,false);
                clamp.Tick(p,spec);
                if(clamp.AwaitingOpen) input.Cancel();
            }

            Step();
            Set(1);
            if(before==0) Step("blind");
            for(int i=0;i<before;i++) Step();
            bool held=before==3;
            bool reclosed=edit=="buttons" || edit=="threshold" || edit=="twice";
            if(edit=="wrong_hand")
            {
                input.BeginGesture(3-side);
                Expect(!input.TrySet(3-side,0),"wrong hand changed latch");
            }
            else
            {
                if(edit=="buttons" || edit=="twice") Set(0);
                if(edit=="twice") Set(1);
                if(edit=="threshold" || edit=="twice") Set(.90f);
                if(edit=="noise") Set(.901f);
                Set(1);
            }
            Step(sample);
            Expect(clamp.Released==0,"unobserved release "+label);
            if(held)
            {
                // A physically attached target stays attached only if all
                // contact and grip checks still pass.
                Expect(clamp.Target==(sample=="free"?310:0),"cancelled release "+label);
                if(sample!="free")
                {
                    for(int i=0;i<4;i++) Step();
                    Expect(!input.Pinching && clamp.Target==0 && clamp.Released==0,"old press after loss "+label);
                }
                else
                {
                    Set(0);
                    Step();
                    Expect(clamp.Released==310,"missed actual release "+label);
                    Step();
                    Expect(clamp.Released==0,"repeated release "+label);
                }
            }
            else if(sample=="free" || sample=="other")
            {
                int target=sample=="free"?310:311;
                bool veto=!reclosed && (before==0?target==310:target==311);
                int start=veto?0:reclosed?1:before+1;
                Expect(clamp.Dwell==start && clamp.Target==(start==3?target:0),"dwell inherited or blocked "+label);
                for(int i=1;i<=3;i++)
                {
                    Step(sample);
                    Expect(clamp.Target==(!veto && start+i>=3?target:0),"wrong recovery "+label);
                }
            }
            else Expect(clamp.Dwell==0 && clamp.Target==0,"invalid contact advanced "+label);
            cases++;
        }
        Console.WriteLine($"PASS {cases} rapid jaw edits, cancelled releases and fresh contact counts");
    }
}
