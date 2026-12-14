using System;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    public enum Smoothing { Raw, MovingAverage, EMA, OneEuro, Kalman }

    // Filter normalized world directions. Translation and head pose remain observed values.
    [Serializable]
    public sealed class GazeFilter
    {
        public Smoothing mode = Smoothing.OneEuro;
        [Min(.01f)] public float noiseDeg=.45f;
        [Min(1)] public float accelerationDegS2=850;
        Vector3 velocity;
        float pp,pv,vv;
        [Min(.01f)] public float minHz = 1.5f, derivativeHz = 1f, emaHz = 6f;
        [Min(0)] public float beta = 3f;
        readonly Vector3[] window = new Vector3[5];
        double last=double.NaN;
        Vector3 raw, filtered, derivative;
        GazeSource source;
        Smoothing prior;
        int count, next;
        public void Reset() { last=double.NaN; count=next=0; derivative=Vector3.zero; }
        static float Alpha(float hz,float dt) => 1f/(1f+1f/(2*Mathf.PI*Mathf.Max(.01f,hz)*dt));
        public Ray Apply(GazeFrame frame)
        {
            if(!frame.Valid || double.IsNaN(frame.Time) || double.IsInfinity(frame.Time)) { Reset(); return default; }
            float dt=(float)(frame.Time-last);
            Vector3 d=frame.Ray.direction;
            if(!(dt>0 && dt<=.15f) || source!=frame.Source || prior!=mode)
            {
                Reset(); filtered=d; raw=d;
                velocity=default; pp=.001f; pv=0; vv=1;
            }
            else if(mode==Smoothing.Kalman)
            {
                // Isotropic constant-velocity state on direction components, with a shared 2x2 covariance.
                float noise=Mathf.Pow(Mathf.Max(.01f,noiseDeg)*Mathf.Deg2Rad,2);
                float q=Mathf.Pow(Mathf.Max(1,accelerationDegS2)*Mathf.Deg2Rad*dt,2);
                float a=pp+2*dt*pv+dt*dt*(vv+.25f*q), b=pv+dt*(vv+.5f*q);
                var prediction=(filtered+velocity*dt).normalized;
                var residual=d-prediction;
                if (residual.sqrMagnitude>Mathf.Max(.03f,36*(a+noise)))
                {
                    filtered=d; velocity=default; pp=noise; pv=0; vv=1;
                }
                else
                {
                    filtered=(prediction+residual*(a/(a+noise))).normalized;
                    velocity=Vector3.ProjectOnPlane(velocity+residual*(b/(a+noise)),filtered);
                    pp=a*noise/(a+noise); pv=b*noise/(a+noise);
                    vv=Mathf.Max(0,vv+q-b*b/(a+noise));
                }
            }
            else if (mode==Smoothing.OneEuro || mode==Smoothing.EMA)
            {
                derivative=Vector3.Lerp(derivative,(d-raw)/dt,Alpha(derivativeHz,dt));
                float cutoff=mode==Smoothing.EMA?emaHz:minHz+Mathf.Max(0,beta)*derivative.magnitude;
                filtered=Vector3.Slerp(filtered,d,Alpha(cutoff,dt)).normalized;
            }
            else filtered=d;
            if(mode==Smoothing.MovingAverage)
            {
                window[next]=d; next=(next+1)%window.Length;
                count=Mathf.Min(window.Length,count+1);
                Vector3 sum=Vector3.zero;
                for(int i=0;i<count;i++) sum+=window[i];
                filtered=sum.sqrMagnitude>.0001f?sum.normalized:d;
            }
            raw=d; last=frame.Time; source=frame.Source; prior=mode;
            return new Ray(frame.Ray.origin,filtered);
        }
    }
}
