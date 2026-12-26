using System;
using System.Linq;

namespace Neuralife.Rehab
{
    // Maps a virtual pad aperture to existing *simulation* channels. No hardware units.
    public sealed class RigProfile
    {
        readonly double[] open,closed;
        public readonly string Model;
        public RigProfile(string model,double[] start,double[] end)
        {
            int count=model=="Elena"?20:model=="RH5"?13:0;
            if(count==0 || start==null || end==null || start.Length!=count || end.Length!=count ||
                !start.Concat(end).All(double.IsFinite)) throw new ArgumentException("channels");
            if(model=="Elena" && start.Concat(end).Any(v=>v<0 || v>1))throw new ArgumentException("controls");
            if(model=="RH5" && start.Where((v,i)=>v>end[i]).Any())throw new ArgumentException("limits");
            Model=model;open=(double[])start.Clone();closed=(double[])end.Clone();
        }
        public double[] Evaluate(TerminalHand hand)
        {
            if(hand.Locked || hand.Model!=(Model=="Elena"?0:1))
                throw new InvalidOperationException("inactive_profile");
            double t=1-(hand.Aperture-hand.Current.Min)/(hand.Current.Max-hand.Current.Min);
            t=Math.Max(0,Math.Min(1,t));
            if(!double.IsFinite(t)) throw new InvalidOperationException("aperture");
            var result=new double[open.Length];
            for(int i=0;i<result.Length;i++)
            {
                // G2 model yaw channels 3 and 5 remain neutral during a scalar wrap.
                result[i]=Model=="RH5" && (i==3 || i==5)?0:open[i]+(closed[i]-open[i])*t;
                if(Model=="RH5" && (result[i]<open[i] || result[i]>closed[i]))throw new ArgumentException("neutral_yaw");
            }
            return result;
        }
    }
}
