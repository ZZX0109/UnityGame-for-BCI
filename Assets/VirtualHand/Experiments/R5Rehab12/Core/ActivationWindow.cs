using System;

namespace Neuralife.Rehab
{
    // Offline, regularly sampled synthetic EMG. Remove DC before estimating RMS.
    public sealed class ActivationWindow
    {
        readonly double[] samples;
        readonly double rest,span;
        int last=-1,filled,next;
        public bool Lost {get;private set;}
        public double? Value {get;private set;}
        public ActivationWindow(double restingRms,double activeRms,int windowMs=50)
        {
            if(!(restingRms>=0 && activeRms>restingRms+1e-6 && activeRms<=1000)
                || windowMs<10 || windowMs>250)throw new ArgumentException("calibration");
            rest=restingRms;span=activeRms-rest;samples=new double[windowMs];
        }
        // Exactly 1 kHz. Lost data cannot be bridged or interpreted as release.
        public double? Feed(int ms,double signal)
        {
            if(Lost || !(Math.Abs(signal)<=1000) || ms<0 || last>=0 && ms-last!=1)
            {Lost=true;Value=null;return null;}
            last=ms;
            samples[next]=signal;next=(next+1)%samples.Length;
            if(filled<samples.Length)filled++;
            if(filled<samples.Length)return null;
            // Center before squaring. E[x²]-E[x]² can trigger on pure DC.
            double avg=0, squares=0;
            foreach(double x in samples)avg+=x-samples[0];
            avg/=filled;
            foreach(double x in samples)
            {
                double centered=(x-samples[0])-avg;
                squares+=centered*centered;
            }
            double rms=Math.Sqrt(squares/filled);
            Value=Math.Min(1,Math.Max(0,(rms-rest)/span));
            return Value;
        }
        // Caller skips warmup only. A lost sample must disarm the current trial.
        public void Apply(TerminalHand hand,int processedMs)
        {
            if(Lost || Value.HasValue)hand.Activation(Value,last,processedMs,"synthetic_emg_rms");
        }
    }
}
