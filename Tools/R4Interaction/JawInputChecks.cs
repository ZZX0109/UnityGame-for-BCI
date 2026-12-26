using Neuralife.R4Interaction;

partial class Check
{
    static void JawInput()
    {
        foreach(int side in new[]{1,2})
        {
            var grip=new HandleGrip(side,42);
            var gate=new JawControl();
            Expect(!gate.CanEdit(side) && !gate.TrySet(side,1),"no tool input before grip");
            gate.Observe(1,grip,true,false);
            Expect(gate.CanEdit(side) && !gate.CanEdit(3-side),"select only physical owner");
            gate.BeginGesture(side);
            Expect(gate.TrySet(side,1) && gate.Pinching,"owner closes jaws");
            gate.EndGesture();
            gate.BeginGesture(3-side);
            Expect(!gate.TrySet(3-side,0) && gate.Pinching,"other hand cannot release target");
            Expect(!gate.TrySet(side,0) && gate.Pinching,"no replay after hand selection");
            gate.BeginGesture(side);
            Expect(gate.TrySet(side,.6f) && !gate.Pinching,"valid slider change");
            foreach(float bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity,-.1f,1.01f})
            {
                gate.BeginGesture(side);
                Expect(!gate.TrySet(side,bad) && gate.Demand==.6f,"reject invalid demand");
                Expect(!gate.TrySet(side,1),"rejected drag stays cancelled");
            }
            foreach(string problem in new[]{"handoff","rebind","tracking","open","duplicate","back","gap","cancel","reset"})
            {
                gate.Reset();
                gate.Observe(1,grip,true,false);
                gate.Observe(2,grip,true,false);
                gate.BeginGesture(side);
                Expect(gate.TrySet(side,1),"prepare interrupted press");
                switch(problem)
                {
                    case "handoff": gate.Observe(3,new HandleGrip(3-side,43),true,false); break;
                    case "rebind": gate.Observe(3,new HandleGrip(side,43),true,false); break;
                    case "tracking": gate.Observe(3,grip,false,false); break;
                    case "open": gate.Observe(3,grip,true,true); break;
                    case "duplicate": gate.Observe(2,grip,true,false); break;
                    case "back": gate.Observe(1,grip,true,false); break;
                    case "gap": gate.Observe(4,grip,true,false); break;
                    case "cancel": gate.Cancel(); break;
                    default: gate.Reset(); break;
                }
                Expect(gate.Demand==0 && !gate.TrySet(side,1) && !gate.TrySet(3-side,1),problem+" discards drag");
                int resume=problem=="reset"?1:problem=="gap"?5:
                    problem=="duplicate" || problem=="back" || problem=="cancel"?3:4;
                gate.Observe(resume,grip,true,false);
                Expect(gate.CanEdit(side) && !gate.TrySet(side,1),"recovery requires new press: "+problem);
                gate.BeginGesture(side);
                Expect(gate.TrySet(side,1),"fresh owner gesture after "+problem);
            }
        }
    }
}
