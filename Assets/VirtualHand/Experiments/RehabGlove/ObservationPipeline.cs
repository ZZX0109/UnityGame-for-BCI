using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    // Same state transitions for the desktop rig and the raw recording verifier.
    public sealed class ObservationPipeline
    {
        readonly GloveSmoother filter;
        GloveKinematicLimiter limiter;
        public readonly float[][] Smooth = { new float[5],new float[5] };
        public ObservationPipeline(float alpha) { filter=new GloveSmoother(alpha); }
        public void Reset(int i){filter.Clear(i);limiter?.Reset(i);}
        public GloveFrame Process(GloveFrame raw, FitProfile fit, float rate, bool personal = true, GloveCalibration legacy = null)
        {
            int i=raw.Hand==SeatedHandSide.Right?1:0;
            var f=filter.Filter(raw,personal);
            Array.Copy(f.Bend,Smooth[i],5);
            for(int j=0;j<5;j++)
                f.Bend[j]=fit!=null?fit.Normalize(j,f.Bend[j]):legacy?.Normalize(raw.Hand,j,f.Bend[j])??f.Bend[j];
            if(rate<=0)return f;
            if(limiter==null||limiter.RatePerSec!=rate)limiter=new GloveKinematicLimiter(rate);
            return limiter.Apply(f);
        }
        public static void Present(float[] bends,FitProfile fit,Exercise task,float[] bounded,float[] channels)
        {
            for(int j=0;j<5;j++)
            {
                float limit=task switch
                {
                    Exercise.Ball=>j==0?.91f:j==1?1:.76f,
                    Exercise.Opposition=>j==0?.57f:j==1?.645f:1,
                    Exercise.Cup=>j==0?.68f:j==1?.958f:.699f,
                    _=>1
                };
                bounded[j]=Mathf.Min(limit,FitProfile.Response(bends[j],fit?.middle[j]??.5f)*(task==Exercise.Cup?1.52f:1));
            }
            FitProfile.Map(bounded,channels,null);
        }
    }
}
