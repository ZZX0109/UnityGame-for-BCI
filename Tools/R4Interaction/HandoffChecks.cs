using System.Collections.Generic;
using System.IO;
using Neuralife.R4Interaction;

partial class Check
{
    static void Handoffs(string[] args)
    {
        foreach(int side in new[]{1,2})
        {
            int other=3-side;
            var hands=new GripTransitions();
            hands.Add(side,other);
            Expect(hands.ShouldWithdraw(side,true) && !hands.ShouldWithdraw(other,true),"only giver disarmed");
            Expect(hands.ShouldWithdraw(other,false),"missing samples disarm even a previous holder");
            hands.Add(0,side);
            Expect(!hands.ShouldWithdraw(side,true),"other verified binding retained");
            var reverse=new GripTransitions();
            reverse.Add(0,side);
            reverse.Add(side,other);
            Expect(!reverse.ShouldWithdraw(side,true),"input withdrawal independent of object order");
            hands=new GripTransitions();
            hands.Add(3,0);
            Expect(!hands.ShouldWithdraw(side,true),"jaw release preserves handle input");
            hands.Add(0,0,side);
            Expect(hands.ShouldWithdraw(side,true),"unverified new binding cannot retain input");
            var gate=new Arbiter();
            var candidate=new[]{new Evidence{Id=101,Fresh=true,Mask=3}};
            gate.Choose(1,candidate,0);
            gate.Choose(2,candidate,0);
            gate.CancelPending();
            Expect(gate.Choose(2,candidate,0)==0 && gate.Reason=="stale_step","cancel preserves anti-replay");
            Expect(gate.Choose(3,candidate,0)==0 && gate.Choose(4,candidate,0)==0
                && gate.Choose(5,candidate,0)==101,"fresh dwell required after withdrawal");
        }
        foreach(int giver in new[]{1,2})
        foreach(bool airborne in new[]{false,true})
        {
            var transfer=new Transfer();
            var events=new List<string>();
            var log=new Trace(args.Length>1?args[1]:"test",17,"exchange","Off",.02,"fixture");
            var sample=new Observation{Owner=giver,Bound=true,Fresh=true,Raised=true};
            void Advance(int step)
            {
                events.Clear();
                transfer.Step(sample,3,events.Add);
                foreach(var kind in events)
                    log.ObjectEvent(step,kind,transfer,giver,101,0,0,0,0);
            }
            Advance(1);
            sample.X=.06f;
            Advance(2);
            sample.Owner=3-giver;
            sample.Raised=airborne;
            Advance(3);
            Expect(string.Join(",",events)==(airborne?"release,grab,lift":"release,grab"),"handoff ordering");
            Expect(transfer.Lifted==airborne && transfer.Carried==airborne,"low handoff must reset prior lift and carry");
            Expect(transfer.PreviousSide==giver && transfer.LastSide==3-giver,"giver and receiver attribution");
            sample.Owner=0; sample.Bound=sample.Raised=sample.Transported=false;
            sample.Inside=sample.Still=sample.Supported=sample.IntendedRelease=true;
            for(int i=4;i<=8;i++) Advance(i);
            Expect(transfer.Scored==airborne && transfer.Drops==0,"no inherited placement at table height");
            Expect(transfer.LastSide==3-giver,"settling does not lose side");
            if(args.Length>0) log.Export(Path.Combine(args[0],"exchange"));
        }
        var pushed=new Transfer();
        var motion=new Observation{Fresh=true,X=.12f,Touch=true,Moving=true};
        void Move()=>pushed.Step(motion,2,_=>{});
        Move();
        motion.Owner=1; motion.Bound=motion.Raised=true;
        Move();
        motion.X+=.01f;
        Move();
        Expect(!pushed.Carried,"pre-lift displacement is not a carry");
        motion.Raised=false;
        motion.Z=.1f;
        Move();
        motion.Raised=true;
        Move();
        Expect(!pushed.Carried,"ground movement is not a carry");
        motion.X+=.04f;
        Move();
        Expect(pushed.Carried,"actual raised displacement");
        motion.Raised=false;
        Move();
        Expect(!pushed.Carried,"lowering outside the goal cancels a previous carry");
        motion.Raised=true;
        Move();
        motion.X+=.05f;
        Move();
        Expect(pushed.Carried,"carry may restart");
        motion.Owner=2; motion.PriorLost=true;
        Move();
        Expect(pushed.Owner==2 && pushed.Drops==1 && !pushed.Carried,"no transfer of stale hand evidence");

        var tool=new Transfer();
        var transitions=new List<string>();
        tool.Step(new Observation{Fresh=true,Bound=true,Owner=3,ToolSide=1,Raised=true,Transported=true},3,transitions.Add);
        transitions.Clear();
        tool.Step(new Observation{Fresh=true,Bound=true,Owner=2,ToolSide=2,IntendedRelease=true},3,transitions.Add);
        Expect(string.Join(",",transitions)=="slip,grab" && tool.Drops==1 && !tool.Carried,
            "lost tool target is not a handoff");
        Expect(!tool.Dropped,"a new holder must not inherit a dropped tool target");
        Expect(tool.PreviousSide==1 && tool.LastSide==2,"lost tool target retains original side");
    }
}
