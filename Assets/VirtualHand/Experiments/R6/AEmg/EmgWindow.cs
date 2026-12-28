using System;
namespace Neuralife.R6
{
    // Standalone synthetic RMS comparator, not the trained UCI classifier.
    public sealed class EmgWindow
    {
        readonly double[] samples=new double[8*200];
        public readonly double[] Rms=new double[8];
        public readonly VirtualGrip Output=new VirtualGrip();
        public double Closure { get; private set; }
        int last=-1, count, intent, held;
        public bool Feed(int ms,double[] value)
        {
            if (Output.Stopped || ms<0 || value==null || value.Length!=8 || last>=0 && ms!=last+1)
                return Stop();
            for(int i=0;i<8;i++)
            {
                if (!(Math.Abs(value[i])<=1)) return Stop();
                samples[i*200+count%200]=value[i];
            }
            last=ms;
            if (++count<200 || count%50!=0) return true;
            double level=0;
            for (int i=0;i<8;i++)
            {
                double mean=0,sum=0;
                for(int k=0;k<200;k++) mean+=samples[i*200+k]/200;
                for(int k=0;k<200;k++) { double d=samples[i*200+k]-mean; sum+=d*d; }
                Rms[i]=Math.Sqrt(sum/200);
                if (Rms[i]<1e-10) return Stop();
                level+=Rms[i]/8;
            }
            int cls=level>5e-5?2:level<3e-5?1:0;
            held=cls==intent?held+1:1; intent=cls;
            if (held>=2 && cls!=0)
            {
                double target=cls==2?Math.Min(1,(level-1e-5)/6e-5):0;
                Closure+=Math.Max(-.14,Math.Min(.14,target-Closure));
            }
            return Output.Apply(ms,Closure,true);
        }
        public bool Stop()
        {
            Array.Clear(samples,0,samples.Length);
            Array.Clear(Rms,0,Rms.Length);
            intent=held=count=0;
            return Output.Apply(last,Closure,false);
        }
    }
}
