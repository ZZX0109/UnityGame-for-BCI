using System;

namespace Neuralife.Rehab
{
    // Calibrate off-line from explicitly labelled dwell durations.
    // Longer thresholds win ties. A missing label never becomes an example.
    public static class DwellCalibration
    {
        public static int? Fit(int[] intended,int[] incidental,int falseCost=3)
        {
            if(intended==null || incidental==null || intended.Length!=incidental.Length ||
                intended.Length<8 || falseCost<1 || falseCost>20 ||
                Array.Exists(intended,x=>x<0) || Array.Exists(incidental,x=>x<0))return null;
            int best=0;long loss=long.MaxValue;
            for(int threshold=350;threshold<=1000;threshold+=25)
            {
                long cost=0;
                for(int i=0;i<intended.Length;i++)
                {
                    if(incidental[i]>=threshold)cost+=falseCost;
                    if(intended[i]<threshold)cost++;
                }
                if(cost<=loss) {best=threshold;loss=cost;}
            }
            return best;
        }
    }

    // A single staircase controls both hemifields. Change only after a full
    // block with valid opportunities on both sides at both eccentricities.
    public sealed class SearchStaircase
    {
        public int Level {get;private set;}
        public int Excluded {get;private set;}
        public int Eligible {get;private set;}
        int streak,block;
        Search active;
        public Search Begin(int orderBit)
        {
            if(active!=null)throw new InvalidOperationException("unfinished");
            var s=new Search((block++&1)^(orderBit&1));
            foreach(var t in s.Items)
            {
                t.Body=Math.Sign(t.Body)*((Math.Abs(t.Body)==20?12:20)+4*Level);
            }
            return active=s;
        }
        public bool End()
        {
            if(active==null || !active.Done && !active.Locked)throw new InvalidOperationException("incomplete");
            if(active.Locked){active=null;Excluded++;return false;}
            var items=active.Items;active=null;
            if(Array.Exists(items,t=>t.Visible==0)) {Excluded++;return false;}
            Eligible++;
            if(Array.Exists(items,t=>t.Fix<0)) {Level=Math.Max(0,Level-1);streak=0;}
            else if(++streak==2) {Level=Math.Min(5,Level+1);streak=0;}
            return true;
        }
    }
}
