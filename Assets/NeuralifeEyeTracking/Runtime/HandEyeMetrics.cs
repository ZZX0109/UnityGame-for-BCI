using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    // A decision is compared only with a recent, sustained gaze that preceded it.
    public sealed class HandEyeMetrics
    {
        public double Start { get; }
        public const string Schema="hand-eye/2";
        public int Assisted { get; private set; }
        readonly Dictionary<(string,string),double> sourceEvents=new Dictionary<(string,string),double>();
        public bool FirstSourceEvent(string id,string kind,double time)
        {
            if(string.IsNullOrEmpty(id) || !(!double.IsNaN(time) && !double.IsInfinity(time)) || time<0 || sourceEvents.ContainsKey((id,kind))) return false;
            sourceEvents[(id,kind)]=time;
            if(kind=="task_hold") Assisted++;
            return true;
        }
        public string Constraint(string id,string hand,double time,bool synchronized)
        {
            FirstSourceEvent(id,"constraint_acquired",time);
            if(synchronized && (!double.IsNaN(time) && !double.IsInfinity(time))) return Grasp(id,hand,time);
            Grabs++;
            LastComparison="unscored";
            return "comparison=unscored;reason=clock_uncalibrated";
        }
        public int Grabs { get; private set; }
        public int Eligible { get; private set; }
        public int Matches { get; private set; }
        public int Switches { get; private set; }
        public int Corrections { get; private set; }
        public double ValidSeconds { get; private set; }
        public string Candidate { get; private set; }
        public double CandidateTime { get; private set; }
        public string LastComparison { get; private set; }
        readonly Dictionary<string,double> first = new Dictionary<string,double>();
        readonly Dictionary<string,double> duration = new Dictionary<string,double>();
        readonly Dictionary<string,Vector3> wrist = new Dictionary<string,Vector3>();
        readonly Dictionary<string,double> onset = new Dictionary<string,double>();
        readonly Dictionary<string,(Vector3 anchor,Vector3 direction)> travel = new Dictionary<string,(Vector3,Vector3)>();
        string current, sustained;
        Vector3? lastPoint;
        double entered, last = double.NaN;
        public HandEyeMetrics(double start) { Start=start; }

        public bool Observe(double now, bool valid, string id, Vector3? point=null)
        {
            if (!valid || !(now>=Start) || now-last>.15)
            {
                current=Candidate=sustained=null; last=double.NaN; lastPoint=null;
                if (!valid || !(now>=Start)) return false;
            }
            if (now<=last) return false;
            if (!double.IsNaN(last))
            {
                ValidSeconds+=now-last;
                if (current!=null)
                    duration[current]=(duration.TryGetValue(current,out double n)?n:0)+now-last;
            }
            last=now; lastPoint=point;
            if (current!=id) { current=id; entered=now; }
            if (now-CandidateTime>.8) Candidate=null;
            if (id==null || now-entered+1e-7<.1) return false;
            if(sustained!=null && sustained!=id) Switches++;
            sustained=id;
            Candidate=id; CandidateTime=now;
            if (first.ContainsKey(id)) return false;
            first[id]=entered;
            return true;
        }

        public double ContactError(string id,Vector3 point,double now)
        {
            if(id==null || current!=id || !lastPoint.HasValue || !(now>=last && now-last<=.15)
                || !GazeFrame.Finite(point)) return double.NaN;
            return Vector3.Distance(lastPoint.Value,point);
        }

        public bool Wrist(string side, Vector3 position, double now)
        {
            if (!GazeFrame.Finite(position)) return false;
            // A coarse trajectory turn proxy. Do not count sub-centimetre jitter.
            if(!travel.TryGetValue(side,out var prev)) travel[side]=(position,Vector3.zero);
            else if((position-prev.anchor).sqrMagnitude>=.0001f)
            {
                var delta=position-prev.anchor;
                if(prev.direction!=Vector3.zero && Vector3.Angle(prev.direction,delta)>=60) Corrections++;
                travel[side]=(position,delta);
            }
            if(onset.ContainsKey(side)) return false;
            if (!wrist.TryGetValue(side,out var p)) wrist[side]=position;
            else if ((position-p).sqrMagnitude>=.005f*.005f) { onset[side]=now; return true; }
            return false;
        }

        public string Timing(string id,string side,double now)
        {
            if (!first.TryGetValue(id,out var t)) return "no_prior_fixation";
            string lead=onset.TryGetValue(side,out double start)?GazeLog.Number(start-t):"";
            return $"first_gaze_s={GazeLog.Number(t-Start)};hand_minus_gaze_s={lead};since_gaze_s={GazeLog.Number(now-t)}";
        }

        public string Grasp(string id,string side,double now)
        {
            Grabs++;
            bool eligible=Candidate!=null && now>=CandidateTime && now-CandidateTime<=.8;
            if(eligible) { Eligible++; if(Candidate==id) Matches++; }
            LastComparison=eligible?(Candidate==id?"match":"mismatch"):"unscored";
            return $"comparison={LastComparison};prior={ (eligible?Candidate:"") };"+Timing(id,side,now);
        }

        public double OtherFraction(string target) => ValidSeconds>0 ?
            1-(duration.TryGetValue(target,out var d)?d:0)/ValidSeconds:double.NaN;
        public string Summary() => $"schema={Schema};grabs={Grabs};assisted={Assisted};scored={Eligible};matches={Matches};switches={Switches};wrist_turns={Corrections};agreement="+
            (Eligible==0?"":GazeLog.Number((double)Matches/Eligible));
    }
}
