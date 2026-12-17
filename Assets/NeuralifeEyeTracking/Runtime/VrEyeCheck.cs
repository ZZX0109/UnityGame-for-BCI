using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Neuralife.EyeTracking.PlayTests")]

namespace Neuralife.EyeTracking
{
    // Combined OpenXR ray in head-local tangent space. Nothing is written back to the headset.
    internal sealed class VrEyeCheck
    {
        const int FitCount=12;
        const double Settle=.35, Hold=.45;
        static readonly Vector2[] Points = {
            new Vector2(-120,0), new Vector2(120,0), new Vector2(360,0), new Vector2(360,190),
            new Vector2(120,190), new Vector2(-120,190), new Vector2(-360,190), new Vector2(-360,0),
            new Vector2(-360,-190), new Vector2(-120,-190), new Vector2(120,-190), new Vector2(360,-190),
            // Separate validation locations. These samples never enter the fit.
            Vector2.zero, new Vector2(-300,140), new Vector2(270,-140),
            new Vector2(270,140), new Vector2(-300,-140)
        };
        readonly Vector2[] observed=new Vector2[Points.Length], expected=new Vector2[Points.Length];
        readonly float[] dx=new float[128], dy=new float[128];
        Vector2 xAxis=Vector2.right, yAxis=Vector2.up, offset;
        double start=double.NaN, last=double.NaN;
        int count;
        public int Index { get; private set; }
        public bool Validating => Index>=FitCount;
        public bool Failed { get; private set; }
        public bool Measured => Index==Points.Length;
        public bool Active => !RawTrial && (Failed || Index<Points.Length);
        public bool RawTrial { get; private set; }
        public string Failure { get; private set; }

        // Failed fits stay failed. Raw trials never apply their coefficients.
        public void TryRaw()
        {
            if(Failed && !Correcting) RawTrial=true;
        }
        public bool Correcting { get; private set; }
        public bool Unstable { get; private set; }
        public Vector2 Point => Points[Index];
        public float Progress { get; private set; }
        public float CandidateMean { get; private set; }
        public float CandidateWorst { get; private set; }
        public float Vertical { get; private set; }
        public string FitDetails { get; private set; }
        public float RawMean { get; private set; }
        public float Mean { get; private set; }
        public float Worst { get; private set; }
        public string Metadata => RawTrial ? ";app_calibration=unverified_raw;calibration_failure="+Failure :
            Active ? ";app_calibration=none" :
            ";app_calibration="+(Correcting?"affine12":"raw_verified")+";validation_n=5;raw_mean_deg="+
            GazeLog.Number(RawMean)+";applied_mean_deg="+GazeLog.Number(Mean)+";max_deg="+GazeLog.Number(Worst)+
            ";affine="+GazeLog.Number(xAxis.x)+"|"+GazeLog.Number(yAxis.x)+"|"+GazeLog.Number(offset.x)+"|"+
            GazeLog.Number(xAxis.y)+"|"+GazeLog.Number(yAxis.y)+"|"+GazeLog.Number(offset.y);

        public void Interrupt()
        {
            start=last=double.NaN;
            Progress=0;
            count=0;
        }

        static Vector2 Slope(Vector3 v) => new Vector2(v.x/v.z,v.y/v.z);
        static Vector3 Direction(Vector2 p) => new Vector3(p.x,p.y,1).normalized;
        Vector2 Map(Vector2 p) => offset+xAxis*p.x+yAxis*p.y;

        public Ray Apply(GazeFrame frame,Ray filtered)
        {
            if(!Correcting || !frame.Valid || !frame.HeadTracked || frame.Source!=GazeSource.OpenXREye)
                return filtered;
            var head=frame.Head.rotation;
            var local=Quaternion.Inverse(head)*filtered.direction;
            if(local.z<.6f) return filtered;
            return new Ray(filtered.origin,head*Direction(Map(Slope(local))));
        }

        public bool Observe(GazeFrame frame, Vector3 target)
        {
            if(Failed || !Active) return false;
            var t=frame.InputTime;
            var toPoint=target-frame.Ray.origin;
            if(frame.Source!=GazeSource.OpenXREye || !frame.Valid || !frame.HeadTracked ||
                !GazeSensor.PoseValid(frame.Head.position,frame.Head.rotation) ||
                !GazeFrame.Finite(toPoint) || toPoint.sqrMagnitude<.001f ||
                double.IsNaN(t) || double.IsInfinity(t))
            { Interrupt(); return false; }
            if(t==last) return false;
            if(t<last || t-last>.15) Interrupt();
            if(double.IsNaN(start)) start=t;
            last=t;
            if(t-start<Settle) return false;
            var inverse=Quaternion.Inverse(frame.Head.rotation);
            var eye=inverse*frame.Ray.direction;
            var goal=inverse*toPoint.normalized;
            // Deliberately allow a displaced fixation. Requiring a hit would exclude uncalibrated users.
            if(eye.z<.6f || goal.z<.6f || Vector3.Angle(eye,goal)>15)
            { Interrupt(); Unstable=true; return false; }
            var p=Slope(eye);
            var q=Slope(goal);
            var delta=q-p;
            dx[count]=delta.x; dy[count]=delta.y; count++;
            Progress=Mathf.Clamp01((float)((t-start-Settle)/Hold));
            if(count<dx.Length && (Progress<1 || count<10)) return false;
            if(Progress<1 || !Stable(dx) || !Stable(dy))
            { Interrupt(); Unstable=true; return false; }

            // Store one robust correspondence per location, independent of render rate.
            expected[Index]=q;
            observed[Index]=expected[Index]-new Vector2(dx[count/2],dy[count/2]);
            Index++;
            Interrupt();
            Unstable=false;
            if(Index==FitCount) Failed=!Fit();
            if(Index==Points.Length) Validate();
            return true;
        }

        bool Stable(float[] samples)
        {
            System.Array.Sort(samples,0,count);
            return samples[count*9/10]-samples[count/10] <= .045f;
        }

        bool Fit()
        {
            Vector2 a=default,b=default;
            for(int i=0;i<FitCount;i++) { a+=observed[i]; b+=expected[i]; }
            a/=FitCount; b/=FitCount;
            float xx=0,xy=0,yy=0;
            Vector2 bx=default,by=default;
            for(int i=0;i<FitCount;i++)
            {
                var p=observed[i]-a;
                var q=expected[i]-b;
                xx+=p.x*p.x; xy+=p.x*p.y; yy+=p.y*p.y;
                bx+=q*p.x; by+=q*p.y;
            }
            float det=xx*yy-xy*xy;
            if(det<.005f) { Failure="coverage"; return false; } // Includes a fixed eye ray while following with the head.
            xAxis=(yy*bx-xy*by)/det;
            yAxis=(xx*by-xy*bx)/det;
            offset=b-xAxis*a.x-yAxis*a.y;
            FitDetails=$" xDeviation={(xAxis-Vector2.right).magnitude:F3} yDeviation={(yAxis-Vector2.up).magnitude:F3} offset={offset.magnitude:F3}";
            if((xAxis-Vector2.right).magnitude>.4f || (yAxis-Vector2.up).magnitude>.4f ||
                offset.magnitude>.26f) { Failure="transform"; return false; }
            for(int i=0;i<FitCount;i++)
                if(Vector3.Angle(Direction(Map(observed[i])),Direction(expected[i]))>3)
                { Failure="residual_"+(i+1); return false; }
            return true;
        }

        void Validate()
        {
            float rawWorst=0;
            for(int i=FitCount;i<Points.Length;i++)
            {
                var target=Direction(expected[i]);
                float raw=Vector3.Angle(Direction(observed[i]),target);
                float corrected=Vector3.Angle(Direction(Map(observed[i])),target);
                // Signed head-local elevation in degrees. Down is negative.
                Vertical+=Mathf.Rad2Deg*(Mathf.Asin(Direction(observed[i]).y)-Mathf.Asin(target.y));
                RawMean+=raw; Mean+=corrected;
                rawWorst=Mathf.Max(rawWorst,raw); Worst=Mathf.Max(Worst,corrected);
            }
            RawMean/=Points.Length-FitCount; Mean/=Points.Length-FitCount;
            // Never make a usable raw ray worse. Both options must pass the same bounds.
            Vertical/=Points.Length-FitCount;
            CandidateMean=Mean;
            CandidateWorst=Worst;
            bool rawOk=RawMean<=1.25f && rawWorst<=1.75f;
            Correcting=Mean<=1.25f && Worst<=1.75f && Mean<RawMean && (!rawOk || Worst<=rawWorst);
            Failed=!Correcting && !rawOk;
            if(Failed) Failure="validation";
            if(!Correcting)
            {
                Mean=RawMean; Worst=rawWorst;
                xAxis=Vector2.right; yAxis=Vector2.up; offset=Vector2.zero;
            }
        }
    }

    internal sealed class VrMenuHold
    {
        const double Duration=1.2;
        EyeLabBoard.Item target;
        bool head, fired;
        Vector2 pressedAt;
        double since, last, lastAction=double.NegativeInfinity;
        public float Progress { get; private set; }

        public void Clear() { target=null; fired=false; Progress=0; }

        // Explicit button and dwell share one latch. Leave the control to arm it again.
        public bool Step(EyeLabBoard.Item item, bool byHead, double now, bool pressed)
        {
            if (item==null || item.Press==null) { Clear(); return false; }
            // Changing pages can put a different control directly under a stationary pointer.
            // Keep it disarmed until the user looks away or deliberately clicks again.
            var center=item.Image.rectTransform.anchoredPosition;
            if (fired && !pressed && (center-pressedAt).sqrMagnitude<55*55) return false;
            if (pressed && now>=lastAction && now-lastAction<.55) return false;
            if (target!=item)
            {
                target=item;
                fired=false;
                since=now;
            }
            if (head!=byHead || now<last || now-last>.15) since=now;
            head=byHead;
            last=now;
            Progress=fired ? 0 : Mathf.Clamp01((float)((now-since)/Duration));
            if (!pressed && (fired || now-since<Duration)) return false;
            pressedAt=center;
            lastAction=now;
            fired=true;
            Progress=0;
            return true;
        }
    }
}
