using System;
using System.Linq;
using Neuralife.R4Interaction;

partial class Check
{
    static void Contention()
    {
        foreach(int seed in new[]{17,81})
        foreach(int size in new[]{2,6,12})
        {
            var clean=Item.Layout(size,seed).Select(x=>new Evidence{
                Id=x.Id,Fresh=true,Mask=x.Id==101?31:x.Id==102?15:0}).ToArray();
            var conflict=clean[0];
            conflict.Blocked=true;
            var random=new Random(seed);
            foreach(var duplicate in new[]{conflict,clean[0]})
            {
                var batch=clean.Append(duplicate).ToArray();
                foreach(var order in new[]{batch,batch.Reverse().ToArray(),batch.OrderBy(_=>random.Next()).ToArray()})
                {
                    var gate=new Arbiter();
                    gate.Choose(1,clean,0);
                    gate.Choose(2,clean,0);
                    Expect(gate.Choose(3,order,0)==0,"conflicting snapshot must not select either cup");
                    Expect(gate.Reason=="duplicate_candidate","duplicate reason");
                    Expect(gate.Choose(4,clean,0)==0 && gate.Choose(5,clean,0)==0 &&
                        gate.Choose(6,clean,0)==101,"require three clean steps after conflict");
                    Expect(gate.Choose(7,order,101)==0 && gate.Reason=="duplicate_candidate",
                        "held target cannot keep support from conflicting samples");
                    Expect(gate.Choose(8,clean,101)==101,"retain verified binding on clean batch");
                }
            }
            foreach(int stale in new[]{1,2})
            {
                var gate=new Arbiter();
                gate.Choose(1,clean,0);
                gate.Choose(2,clean,0);
                Expect(gate.Choose(stale,clean,0)==0 && gate.Reason=="stale_step","stale snapshot");
                Expect(gate.Choose(3,clean,0)==0 && gate.Choose(4,clean,0)==0 &&
                    gate.Choose(5,clean,0)==101,"cannot carry dwell across replay");
            }
        }
        foreach(var invalid in new[]{new Evidence{Id=-4,Mask=31,Fresh=true},new Evidence{Id=0,Mask=31,Fresh=true},
            new Evidence{Id=1,Mask=-1,Fresh=true},new Evidence{Id=1,Mask=63,Fresh=true}})
        {
            var gate=new Arbiter();
            Expect(!invalid.Qualified,"malformed support");
            Expect(gate.Choose(1,new[]{invalid},0)==0 && gate.Reason=="invalid_candidate","invalid sample reason");
        }
    }
}
