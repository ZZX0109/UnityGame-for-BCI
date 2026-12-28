using System;
using System.Collections.Generic;
using Neuralife.R4Interaction;

partial class Check
{
    static void Recovery()
    {
        ToolCompetition();
        int cases=0;
        foreach(int side in new[]{1,2})
        foreach(bool fine in new[]{false,true})
        foreach(int before in new[]{0,1,2,3})
        foreach(string fault in new[]{"owned","left","right","no_batch","swapped","tracking"})
        {
            var spec=new ToolSpec(fine);
            var grip=new HandleGrip(side,9);
            var clamp=new Clamp();
            var input=new JawControl();
            var plate=new PlateRoute();
            var target=new Transfer();
            var edges=new List<string>();
            var good=new Pair{Grip=grip,Fresh=true,HasTipBatch=true,Gap=spec.Min,Distance=spec.Span,
                Left=310,Right=310,LeftDot=1,RightDot=1};
            int tick=0;
            void Sample(Pair p,PlateZone zone=PlateZone.Outside)
            {
                clamp.ObserveInput(input,++tick,p.Grip,p.Fresh,false);
                p.Pinching=input.Pinching;
                clamp.Tick(p,spec);
                if(clamp.AwaitingOpen) input.Cancel();
                bool held=clamp.Target==310, released=clamp.Released==310;
                bool raised=held && zone!=PlateZone.Lip;
                plate.Observe(tick,zone,raised,held,!held && !p.Reserved,released,p.Fresh?p.Grip:default);
                target.Step(new Observation{FixedStep=tick,Owner=held?3:0,ToolSide=side,
                    Bound=held || p.Reserved,Fresh=p.Fresh,Raised=raised,Inside=zone==PlateZone.Inside,
                    IntendedRelease=released,Transported=plate.Eligible,SettlementBlocked=!plate.CanSettle,
                    Supported=!held,Still=!held},16,edges.Add);
            }
            void Close()
            {
                input.BeginGesture(side);
                Expect(input.TrySet(side,1),"fresh press allowed");
            }
            Sample(good);
            Close();
            for(int i=0;i<before;i++) Sample(good);
            bool heldBefore=before==3;
            if(heldBefore) Sample(good,PlateZone.Inside);
            Expect(plate.Eligible==heldBefore,"only completed crossing eligible");
            var broken=good;
            switch(fault)
            {
                case "owned": broken.Reserved=true; break;
                case "left": broken.Left=0; break;
                case "right": broken.Right=0; break;
                case "no_batch": broken.HasTipBatch=false; broken.Left=broken.Right=0; break;
                case "swapped": broken.Left=broken.Right=311; break;
                case "tracking": broken.Fresh=false; break;
            }
            Sample(broken,PlateZone.Inside);
            bool interrupted=before>0 || fault=="owned" || fault=="tracking";
            if(!interrupted)
            {
                // One-sided approach in free space is normal before the first valid pair.
                Expect(input.Pinching && clamp.Target==0,"allow initial approach");
                continue;
            }
            for(int i=0;i<18;i++) Sample(good,PlateZone.Inside);
            string label=fault+" after "+before;
            Expect(clamp.Target==0 && clamp.Dwell==0 && !input.Pinching,"stale auto-grab: "+label);
            Expect(!input.TrySet(side,1),"interrupted drag cannot resume: "+label);
            Expect(!plate.Eligible && !plate.CanSettle && !target.Scored && target.Drops==(heldBefore?1:0),
                "lost route or duplicated loss: "+label);
            Expect(!edges.Contains("release") && !edges.Contains("placed"),"fault never credited");
            Close();
            for(int i=1;i<=3;i++)
            {
                Sample(good);
                Expect(clamp.Dwell==i && clamp.Target==(i==3?310:0),"restart from zero: "+label);
            }
            Sample(good,PlateZone.Inside);
            Expect(input.TrySet(side,0),"operator opens");
            for(int i=1;i<=18;i++)
            {
                Sample(good,PlateZone.Inside);
                Expect((clamp.Released==310)==(i==1) && target.Scored==(i>=16),"one clean release then rest");
            }
            Expect(edges.FindAll(e=>e=="release").Count==1 && edges.FindAll(e=>e=="placed").Count==1 &&
                target.Drops==(heldBefore?1:0),"exactly one credit after recovery");
            cases++;
        }
        Console.WriteLine("PASS "+cases+" interrupted jaw recoveries and 16 approach controls");
    }

    static void ToolCompetition()
    {
        foreach(int side in new[]{1,2})
        foreach(bool reverse in new[]{false,true})
        foreach(int id in new[]{310,311})
        {
            int other=621-id;
            var grip=new HandleGrip(side,15);
            var tool=new ToolSpec(false);
            var pair=new Pair{Left=id,Right=id,LeftDot=1,RightDot=1,Grip=grip,HasTipBatch=true,
                Fresh=true,Gap=tool.Min,Distance=tool.Span,Pinching=true};
            var clamp=new Clamp();
            var gate=new Arbiter();
            var order=reverse?new[]{other,id}:new[]{id,other};
            int Pick(int step)
            {
                var evidence=Array.ConvertAll(order,k=>new Evidence{
                    Id=k,Mask=k==id?3:0,Fresh=true});
                return gate.Choose(step,evidence,0,clamp.Target);
            }
            // Both mature on the same step. Only a confirmed host binding reserves the body.
            for(int step=1;step<=6;step++)
            {
                int handPick=Pick(step);
                var p=pair;
                foreach(int k in order) clamp.ObserveReservation(ref p,k,step==3 && k==handPick);
                clamp.Tick(p,tool);
                Expect(clamp.Target==0 && (step!=3 || handPick==id && clamp.Reason=="owned"),
                    "host claim preempts jaws and cannot be inherited on release");
            }
            var open=pair;
            open.Pinching=false;
            clamp.Tick(open,tool);
            for(int j=0;j<3;j++)
            {
                var p=pair;
                clamp.ObserveReservation(ref p,other,true);
                clamp.Tick(p,tool);
            }
            Expect(clamp.Target==id,"unrelated hand binding never blocks jaws");
            for(int step=7;step<=10;step++) Expect(Pick(step)==0,"no hand takeover or dwell during clamp");
            clamp.Tick(open,tool);
            Expect(clamp.Released==id,"voluntary release");
            for(int step=11;step<=16;step++) Expect(Pick(step)==0,"old hand press stole released fruit");
            Expect(gate.Reason=="retry_grip" && gate.QualifiedCount==0,"tell operator to re-grip");
            Expect(Pick(16)==0 && Pick(17)==0 && gate.Reason=="retry_grip","duplicate cannot clear contention");
            gate.EndGesture();
            Expect(Pick(18)==0 && Pick(19)==0 && Pick(20)==id,"new hand closure needs three fresh samples");
            gate=new Arbiter();
            var neighbors=Array.ConvertAll(order,k=>new Evidence{Id=k,Mask=3,Fresh=true});
            for(int step=1;step<=3;step++)
                Expect(gate.Choose(step,neighbors,0,step==1?id:0)==(step==3?other:0),
                    "blocked claim cannot exclude a free neighbor");
            Expect(gate.Choose(4,neighbors,0,0,false)==0,"opening the hand resets its blocked targets");
            Expect(Pick(5)==0 && Pick(6)==0 && Pick(7)==id,"re-arm through host input");
            foreach(int contact in new[]{0,1,2})
            {
                var p=pair;
                p.Left=contact==1?id:0;
                p.Right=contact==2?id:0;
                p.CheckReservation(id,true,contact==0?id:0);
                Expect(p.Reserved,"symmetric reservation includes prior tether with no patches");
            }
        }
        Console.WriteLine("PASS 8 simultaneous fruit claims, both arbitration orders");
    }
}
