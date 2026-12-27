using System;
using System.Numerics;

namespace Neuralife.Rehab
{
    // Three head-local landmarks per channel in Face.Channels order. Each region
    // requires two fresh landmarks. Low confidence clears its smoothing history.
    public sealed class FaceRegions
    {
        readonly Vector3[] neutral;
        readonly double scale;
        readonly double?[] filtered=new double?[5];
        readonly double[] offsets=new double[3];
        int last=-1;
        static bool Valid(Pose p)=>p.P.Length()<10 && Math.Abs(p.Q.LengthSquared()-1)<.001;

        public FaceRegions(Vector3[] landmarks,Pose head,double faceSpan)
        {
            if(landmarks==null || landmarks.Length!=15 || !(faceSpan>.01 && faceSpan<.6)
                || !Valid(head) || Array.Exists(landmarks,x=>!(x.Length()<10)))
                throw new ArgumentException("neutral");
            neutral=Array.ConvertAll(landmarks,x=>Face.Local(x,head));
            scale=faceSpan*.1;
        }

        public void Sample(Face destination,int ms,Pose head,Vector3?[] landmarks,double[] confidence)
        {
            if(destination.Locked || destination.Done)return;
            if(ms<=last || ms<0 || landmarks==null || landmarks.Length!=15 || confidence==null || confidence.Length!=15)
            {destination.Halt("region_input");return;}
            if(destination.Frozen || ms-last>120)Array.Clear(filtered,0,5);
            double alpha=1-Math.Exp(-(ms-last)/45.0);
            last=ms;
            if(destination.Frozen)return;
            for(int c=0;c<5;c++)
            {
                int n=0;
                for(int i=c*3;i<c*3+3;i++)
                {
                    if(!Valid(head) || !landmarks[i].HasValue || !(confidence[i]>=.7 && confidence[i]<=1)
                        || !(landmarks[i].Value.Length()<10))continue;
                    var relative=Face.Local(landmarks[i].Value,head)-neutral[i];
                    offsets[n++]=relative.Y*(c==0?-1:1)/scale;
                }
                if(n<2) {filtered[c]=null;continue;}
                Array.Sort(offsets,0,n);
                double value=Math.Max(0,Math.Min(1,n==3?offsets[1]:(offsets[1]+offsets[0])/2));
                filtered[c]=filtered[c].HasValue?filtered[c]+alpha*(value-filtered[c]):value;
            }
            destination.Feed(ms,filtered);
        }
    }
}
