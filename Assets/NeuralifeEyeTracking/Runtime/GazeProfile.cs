using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    // Within-session tuning only. Rates are engineering gates on the stable window,
    // not device accuracy specifications. Render opportunities and unique inputs differ.
    public sealed class GazeProfile
    {
        const double MinFraction = .8, FitLimitDeg = 6;
        struct Counts { public int Frames, Tracked, Independent, Scored, Fit; }
        readonly Counts[] regions = new Counts[9];
        readonly List<float> speed = new List<float>(), errors = new List<float>();
        double clock = double.NaN, lastFit = double.NaN;
        bool started;
        int fitted;
        string fault;
        Vector3 previous;
        int prior = -1;
        public GazeSource Source { get; private set; }
        public float Speed { get; private set; }
        public float Dispersion { get; private set; }
        public float Noise { get; private set; }
        public bool Ready { get; private set; }
        public string Rejection { get; private set; }
        public double MedianError { get; private set; } = double.NaN;

        public void Observe(GazeFrame f,int region,double angle)
        {
            if (Ready || region<0 || region>=regions.Length) return;
            if (!started) { Source=f.Source; started=true; }
            ref var c = ref regions[region];
            c.Frames++;
            if (Source!=f.Source) { fault="source_changed"; return; }
            if (!f.Valid) { lastFit=double.NaN; return; }
            c.Tracked++;
            double t=f.Source==GazeSource.OpenXREye ? f.InputTime : f.Time;
            if (double.IsNaN(t) || double.IsInfinity(t) || t<clock) { fault="invalid_clock"; return; }
            if (t==clock) return; // Preserve the high-water mark across dropout and region boundaries.
            clock=t;
            c.Independent++;
            if (!(angle>=0 && angle<=180)) { lastFit=double.NaN; return; }
            c.Scored++;
            errors.Add((float)angle);
            if (angle>FitLimitDeg) { lastFit=double.NaN; return; }
            c.Fit++; fitted++;
            // Downsample only the speed pairs. Fast updates still contribute to quality.
            if (region==prior && t-lastFit<.008) return;
            if (region==prior && t-lastFit<=.075)
                speed.Add((float)(FixationDetector.Angle(previous,f.Ray.direction)/(t-lastFit)));
            previous=f.Ray.direction; lastFit=t; prior=region;
        }

        static float Median(List<float> data)
        {
            data.Sort();
            return .5f*(data[(data.Count-1)/2]+data[data.Count/2]);
        }

        string QualityIssue()
        {
            if (fault!=null) return fault;
            if (MedianError>3) return "median_error";
            foreach (var c in regions)
            {
                if (c.Tracked<c.Frames*MinFraction) return "tracking_coverage";
                if (c.Scored<c.Independent*MinFraction) return "scoring_coverage";
                if (c.Fit<c.Scored*MinFraction) return "outlier_fraction";
                if (c.Fit<8) return "insufficient_samples";
            }
            return speed.Count<72 ? "insufficient_pairs" : null;
        }

        public bool Freeze()
        {
            if (Ready) return true;
            if (errors.Count>0) MedianError=Median(errors);
            Rejection=QualityIssue();
            if (Rejection!=null) return false;
            var fit=errors.FindAll(e=>e<=FitLimitDeg);
            float median=Median(fit);
            var deviations=fit.ConvertAll(e=>Mathf.Abs(e-median));
            Noise=Mathf.Clamp(1.4826f*Median(deviations),.1f,1.2f);
            speed.Sort();
            Speed=Mathf.Clamp(speed[(int)(speed.Count*.9f)]*1.2f,20,60);
            Dispersion=Mathf.Clamp(Noise*5,1,3);
            return Ready=true;
        }

        public string RegionDescription(int region)
        {
            var c=regions[region];
            return $"profile_frames={c.Frames};tracked={c.Tracked};independent={c.Independent};scored={c.Scored};excluded={c.Scored-c.Fit};fit={c.Fit}";
        }

        public string Description =>
            $"profile_scored={errors.Count};profile_median_deg={GazeLog.Number(MedianError)};profile_pairs={speed.Count}"+
            (Ready ? $";profile_n={fitted};noise_deg={GazeLog.Number(Noise)};suggest_ivt={GazeLog.Number(Speed)};suggest_idt={GazeLog.Number(Dispersion)}"
                   : $";profile_reason={Rejection}");
    }
}
