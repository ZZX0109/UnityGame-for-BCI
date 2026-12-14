using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    // Within-session tuning only. Never train on test targets during selection.
    public sealed class GazeProfile
    {
        readonly List<float> speed=new List<float>();
        readonly List<float> error=new List<float>();
        readonly int[] counts=new int[9];
        double last=double.NaN;
        Vector3 previous;
        int prior=-1;
        public GazeSource Source { get; private set; }
        public float Speed { get; private set; }
        public float Dispersion { get; private set; }
        public float Noise { get; private set; }
        public bool Ready { get; private set; }
        public void Observe(GazeFrame f,int region,double angle)
        {
            if(Ready) return;
            if(!f.Valid || !(angle>=0 && angle<=6) || region<0 || region>=9)
            { last=double.NaN; return; }
            if(error.Count==0) Source=f.Source;
            if(Source!=f.Source) { last=double.NaN; return; }
            double t=f.Source==GazeSource.OpenXREye?f.InputTime:f.Time;
            if(double.IsNaN(t) || double.IsInfinity(t) || t-last<.008) return;
            if(region==prior && t-last<=.075)
                speed.Add((float)(FixationDetector.Angle(previous,f.Ray.direction)/(t-last)));
            counts[region]++; error.Add((float)angle);
            previous=f.Ray.direction; last=t; prior=region;
        }
        public bool Freeze()
        {
            if(Ready) return true;
            if(speed.Count<72 || Array.Exists(counts,c=>c<8)) return false;
            speed.Sort(); error.Sort();
            float median=error[error.Count/2];
            if(median>3) return false;
            var deviations=error.ConvertAll(e=>Mathf.Abs(e-median));
            deviations.Sort();
            Noise=Mathf.Clamp(1.4826f*deviations[deviations.Count/2],.1f,1.2f);
            Speed=Mathf.Clamp(speed[(int)(speed.Count*.9f)]*1.2f,20,60);
            Dispersion=Mathf.Clamp(Noise*5,1,3);
            return Ready=true;
        }
        public string Description => $"profile_n={error.Count};noise_deg={GazeLog.Number(Noise)};suggest_ivt={GazeLog.Number(Speed)};suggest_idt={GazeLog.Number(Dispersion)}";
    }
}
