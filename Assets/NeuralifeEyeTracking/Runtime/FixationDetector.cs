using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    [Serializable]
    public sealed class FixationDetector
    {
        [Min(1)] public float velocityDegS=30;
        [Min(.01f)] public float minSeconds=.10f;
        [Min(.01f)] public float dispersionDeg=1.5f;
        [Min(1)] public float rapidDegS=60;
        public double WorldSpeed { get; private set; } = double.NaN;
        public double RelativeSpeed { get; private set; } = double.NaN;
        public double Dispersion { get; private set; } = double.NaN;
        public bool Ivt { get; private set; }
        public bool Idt { get; private set; }
        public bool RapidCandidate { get; private set; }
        public bool SaccadeCandidateEnded { get; private set; }
        public double SaccadeSeconds { get; private set; }
        public double SaccadeDegrees { get; private set; }
        public bool Lost { get; private set; }
        public bool Recovered { get; private set; }
        public bool Gap { get; private set; }
        public int Interruptions { get; private set; }
        public double RecoverySeconds { get; private set; }
        double since, rapidStart, lossAt=double.NaN;
        Vector3 rapidOrigin;
        GazeFrame previous;
        // Keep the sample immediately preceding the left edge of the I-DT window.
        readonly List<(double t,Vector3 d)> window = new List<(double,Vector3)>(32);

        public void Reset()
        {
            previous=default; lossAt=double.NaN; Interruptions=0;
            Clear();
        }
        void Clear()
        {
            Ivt=Idt=RapidCandidate=SaccadeCandidateEnded=Lost=Recovered=Gap=false;
            WorldSpeed=RelativeSpeed=Dispersion=double.NaN; window.Clear();
        }
        public static double Angle(Vector3 a, Vector3 b) =>
            Mathf.Atan2(Vector3.Cross(a,b).magnitude,Mathf.Clamp(Vector3.Dot(a,b),-1,1))*Mathf.Rad2Deg;

        public void Push(GazeFrame f)
        {
            Lost=Recovered=SaccadeCandidateEnded=Gap=false;
            double dt=f.Time-previous.Time;
            if (previous.Source!=f.Source || !(dt>0)) Reset();
            if(!f.Valid)
            {
                Clear();
                if(previous.Valid) { Lost=true; Interruptions++; lossAt=f.Time; }
                previous=f;
                return;
            }
            var d=f.Ray.direction;
            if(!previous.Valid || dt>.15)
            {
                Clear(); Gap=previous.Valid;
                since=f.Time;
                if (!double.IsNaN(lossAt))
                {
                    Recovered=true; RecoverySeconds=f.Time-lossAt;
                    lossAt=double.NaN;
                }
            }
            else
            {
                var old=previous.Ray.direction;
                WorldSpeed=Angle(old,d)/dt;
                RelativeSpeed=f.HeadTracked && previous.HeadTracked ?
                    Angle(Quaternion.Inverse(previous.Head.rotation)*old,Quaternion.Inverse(f.Head.rotation)*d)/dt : double.NaN;
                if(WorldSpeed>=velocityDegS) since=f.Time;
                Ivt=f.Time-since+1e-7>=minSeconds;
                bool fast=WorldSpeed>=rapidDegS;
                if(fast && !RapidCandidate) { rapidOrigin=old; rapidStart=previous.Time; }
                if(!fast && RapidCandidate)
                {
                    SaccadeSeconds=previous.Time-rapidStart;
                    SaccadeDegrees=Angle(rapidOrigin,old);
                    SaccadeCandidateEnded=SaccadeSeconds>=.012 && SaccadeSeconds<=.12 && SaccadeDegrees>=1;
                }
                RapidCandidate=fast;
            }
            window.Add((f.Time,d));
            while(window.Count>1 && f.Time-window[1].t+1e-7>=minSeconds) window.RemoveAt(0);
            if(f.Time-window[0].t+1e-7>=minSeconds)
            {
                // Local tangent axes avoid azimuth wrap at ±180 degrees.
                var basis=Quaternion.Inverse(Quaternion.LookRotation(window[0].d,
                    Mathf.Abs(window[0].d.y)>.98f?Vector3.forward:Vector3.up));
                Vector2 min=Vector2.zero,max=Vector2.zero;
                foreach(var p in window)
                {
                    Vector3 v=basis*p.d;
                    Vector2 a=new Vector2(Mathf.Atan2(v.x,v.z),Mathf.Atan2(v.y,v.z))*Mathf.Rad2Deg;
                    min=Vector2.Min(min,a); max=Vector2.Max(max,a);
                }
                Dispersion=max.x-min.x+max.y-min.y;
                Idt=Dispersion<=dispersionDeg;
            }
            previous=f;
        }
    }

    // Analysis always uses the original ray. Only the UI and candidate ranking take the smoothed ray.
    [Serializable]
    public sealed class GazeProcessing
    {
        public GazeFilter filter=new GazeFilter();
        public FixationDetector detector=new FixationDetector();
        public Ray Interaction { get; private set; }
        public string RawTarget { get; set; }
        public Vector3? RawPoint { get; set; }
        public string LockedTarget { get; private set; }
        public bool LockChanged { get; private set; }
        public string PreviousLock { get; private set; }
        [Min(.1f)] public float lockSeconds=.5f;
        readonly GazeSelection lockGate=new GazeSelection();
        public void Reset()
        {
            filter.Reset(); detector.Reset(); lockGate.Reset();
            LockedTarget=PreviousLock=RawTarget=null; RawPoint=null; LockChanged=false;
        }
        public void Process(GazeFrame frame) => Process(frame,null);

        internal void Process(GazeFrame frame, VrEyeCheck check)
        {
            detector.Push(frame);
            Interaction=filter.Apply(frame);
            if(check!=null) Interaction=check.Apply(frame,Interaction);
            RawTarget=null; RawPoint=null;
        }
        public void Resolve(GazeFrame frame,string target)
        {
            lockGate.Step(frame,target,ConfirmMode.Dwell,lockSeconds,false);
            PreviousLock=LockedTarget;
            LockedTarget=frame.Valid && lockGate.Confirmed?lockGate.Target:null;
            LockChanged=PreviousLock!=LockedTarget;
        }
    }
}
