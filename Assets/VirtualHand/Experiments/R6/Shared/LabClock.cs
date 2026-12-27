using System;
namespace Neuralife.R6
{
    public sealed class LabClock
    {
        double lag;
        public bool Stopped{get;private set;}
        public long Ticks{get;private set;}
        public readonly Guid Session=Guid.NewGuid();
        public void Stop(){lag=0;Stopped=true;}
        public void Pump(double elapsed,Action step)
        {
            if(Stopped)return;
            if(!(elapsed>=0&&lag+elapsed<=.25)){Stop();return;}
            lag+=elapsed;
            while(lag>=.01-1e-10&&!Stopped){lag-=.01;step();if(!Stopped)Ticks++;}
        }
    }
}
