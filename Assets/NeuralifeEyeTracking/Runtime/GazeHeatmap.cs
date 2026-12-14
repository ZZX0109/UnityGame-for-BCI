using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    /// <summary>Sparse world-space occupancy. Weight by seconds, never bridge invalid samples.</summary>
    public sealed class GazeHeatmap
    {
        readonly Dictionary<Vector3Int,double> bins=new Dictionary<Vector3Int,double>();
        readonly float size;
        Vector3Int? last;
        double time;
        public int Count=>bins.Count;
        public double Seconds { get; private set; }
        public GazeHeatmap(float sizeM=.02f)
        {
            if(!(sizeM>0) || float.IsInfinity(sizeM)) throw new ArgumentOutOfRangeException(nameof(sizeM));
            size=sizeM;
        }
        public void Clear() { bins.Clear(); last=null; Seconds=0; }
        public void Push(double now,Vector3? hit)
        {
            if(!hit.HasValue || !GazeFrame.Finite(hit.Value)) { last=null; return; }
            double dt=now-time;
            if(last.HasValue && dt>0 && dt<=.15)
            {
                var key=last.Value;
                bins.TryGetValue(key,out var total);
                bins[key]=total+dt; Seconds+=dt;
            }
            last=Vector3Int.FloorToInt(hit.Value/size); time=now;
        }
        public void Export(GazeLog log,GazeFrame frame,string task)
        {
            foreach(var bin in bins)
                log.Write(frame,task,"heat_voxel",point:((Vector3)bin.Key+Vector3.one*.5f)*size,dwell:bin.Value,
                    result:"voxel_m="+GazeLog.Number(size));
        }
    }
}
