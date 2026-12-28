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
        readonly float[] goalX=new float[128], goalY=new float[128];
        readonly float[] pitch=new float[128], originHeight=new float[128], originEffect=new float[128];
        Vector2 xAxis=Vector2.right, yAxis=Vector2.up, offset;
        double start=double.NaN, last=double.NaN;
        int count;
        public int Index { get; private set; }
        public bool Validating => Index>=FitCount && !(Failed && !Measured);
        public bool TrainingOnly { get; private set; }
        public bool Strict => Measured && !Failed && !TrainingOnly;
        public int RetryIndex { get; private set; }=-1;
        public bool CanRepeat => !RawTrial && (RetryIndex>=0 || TrainingOnly || Failed && Measured);
        public int Retakes { get; private set; }
        public bool SinglePoint { get; private set; }
        public bool Rechecking { get; private set; }
        public float CorrectedVertical { get; private set; }
        public string PointDetails { get; private set; }

        // Work on a new attempt. The last accepted calibration remains immutable.
        public VrEyeCheck Repeat()
        {
            if(!CanRepeat || RawTrial) return null;
            var next=new VrEyeCheck {
                Index=RetryIndex>=0?RetryIndex:FitCount, SinglePoint=RetryIndex>=0,
                Retakes=Retakes+1, Rechecking=RetryIndex<0,
                xAxis=xAxis, yAxis=yAxis, offset=offset
            };
            observed.CopyTo(next.observed,0);
            expected.CopyTo(next.expected,0);
            return next;
        }

        public bool BetterThan(VrEyeCheck prior)
        {
            if(!Measured || Failed) return false;
            if(prior==null) return true;
            if(Strict!=prior.Strict) return Strict;
            return Mean<prior.Mean || (Mean==prior.Mean && Worst<prior.Worst);
        }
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
        // Session trim is applied after fitting. The raw observations and validation metrics stay immutable.
        internal Vector2 Trim { get; private set; }
        internal bool Trimmed => Trim!=Vector2.zero;
        internal void Nudge(Vector2 step)
        {
            if(!Measured || Failed || RawTrial) return;
            var value=step==Vector2.zero?Vector2.zero:Trim+.25f*step;
            Trim=new Vector2(Mathf.Clamp(value.x,-6,6),Mathf.Clamp(value.y,-6,6));
        }
        internal static Vector2 Angles(Vector3 v) =>
            new Vector2(Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg,Elevation(v));

        public string Metadata => RawTrial ? ";app_calibration=unverified_raw;calibration_failure="+Failure :
            Active ? ";app_calibration=none" :
            ";app_calibration="+(Trimmed?"manual_training":TrainingOnly?"affine12_training":Correcting?"affine12":"raw_verified")+
            ";trim_x_deg="+GazeLog.Number(Trim.x)+";trim_y_deg="+GazeLog.Number(Trim.y)+
            ";metrics_before_trim="+(Trimmed?"1":"0")+";strict_pass="+(Strict && !Trimmed?"1":"0")+";retakes="+Retakes+";partial_validation="+(SinglePoint?"1":"0")+
            ";vertical_raw_deg="+GazeLog.Number(Vertical)+";vertical_candidate_deg="+GazeLog.Number(CorrectedVertical)+
            ";validation_n=5;raw_mean_deg="+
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
            if((!Correcting && !Trimmed) || !frame.Valid || !frame.HeadTracked || frame.Source!=GazeSource.OpenXREye)
                return filtered;
            var head=frame.Head.rotation;
            var local=Quaternion.Inverse(head)*filtered.direction;
            if(local.z<.6f) return filtered;
            if(Correcting) local=Direction(Map(Slope(local)));
            if(Trimmed)
            {
                var a=Angles(local)+Trim;
                local=Quaternion.Euler(-a.y,a.x,0)*Vector3.forward;
            }
            return new Ray(filtered.origin,head*local);
        }

        static float Elevation(Vector3 v) => Mathf.Atan2(v.y,Mathf.Sqrt(v.x*v.x+v.z*v.z))*Mathf.Rad2Deg;
        float Median(float[] values)
        {
            System.Array.Sort(values,0,count);
            return values[count/2];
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
            goalX[count]=q.x; goalY[count]=q.y;
            pitch[count]=Elevation(frame.Head.rotation*Vector3.forward);
            originHeight[count]=1000*(inverse*(frame.Ray.origin-frame.Head.position)).y;
            originEffect[count]=Elevation(inverse*(target-frame.Head.position))-Elevation(goal);
            dx[count]=delta.x; dy[count]=delta.y; count++;
            Progress=Mathf.Clamp01((float)((t-start-Settle)/Hold));
            if(count<dx.Length && (Progress<1 || count<10)) return false;
            if(Progress<1 || !Stable(dx) || !Stable(dy))
            { Interrupt(); Unstable=true; return false; }

            // Use the same stable window for both gaze and target.
            expected[Index]=new Vector2(Median(goalX),Median(goalY));
            observed[Index]=expected[Index]-new Vector2(dx[count/2],dy[count/2]);
            var raw=Direction(observed[Index]);
            var aim=Direction(expected[Index]);
            PointDetails=$"id={Index+1} n={count} pitch={Median(pitch):F2} eyeYmm={Median(originHeight):F1} "+
                $"originEffect={Median(originEffect):F2} targetY={Elevation(aim):F2} rawXerr={Angles(raw).x-Angles(aim).x:F2} rawYerr={Elevation(raw)-Elevation(aim):F2}";
            if(Validating)
            {
                var mapped=Direction(Map(observed[Index]));
                PointDetails+=$" correctedXerr={Angles(mapped).x-Angles(aim).x:F2} correctedYerr={Elevation(mapped)-Elevation(aim):F2} error={Vector3.Angle(mapped,aim):F2}";
            }
            Interrupt();
            Unstable=false;
            Index=SinglePoint?(Validating?Points.Length:FitCount):Index+1;
            if(Index==FitCount)
            {
                SinglePoint=false;
                Failed=!Fit();
            }
            if(Index==Points.Length) Validate();
            return true;
        }

        bool Stable(float[] samples)
        {
            System.Array.Sort(samples,0,count);
            return samples[count*9/10]-samples[count/10] <= .045f;
        }

        // Find an isolated bad location only if the other eleven define a bounded fit.
        // A leave-one-out model is diagnostic only. All 12 points are required for use.
        bool Fit()
        {
            if(Solve(-1,out var reason,out var details,out _))
            {
                FitDetails=details;
                return true;
            }
            Failure=reason; FitDetails=details;
            float best=float.PositiveInfinity;
            for(int k=0;k<FitCount;k++)
            {
                if(!Solve(k,out _,out _,out float score) || score>=best || Error(k)<=3) continue;
                RetryIndex=k;
                best=score;
            }
            if(RetryIndex>=0) FitDetails+=" retryFit="+(RetryIndex+1);
            return false;
        }

        float Error(int i) => Vector3.Angle(Direction(Map(observed[i])),Direction(expected[i]));

        bool Solve(int skip,out string reason,out string details,out float score)
        {
            reason=details=null; score=0;
            int n=skip<0?FitCount:FitCount-1;
            Vector2 a=default,b=default;
            for(int i=0;i<FitCount;i++)
                if(i!=skip) { a+=observed[i]; b+=expected[i]; }
            a/=n; b/=n;
            float xx=0,xy=0,yy=0;
            Vector2 bx=default,by=default;
            for(int i=0;i<FitCount;i++)
            {
                if(i==skip) continue;
                var p=observed[i]-a;
                var q=expected[i]-b;
                xx+=p.x*p.x; xy+=p.x*p.y; yy+=p.y*p.y;
                bx+=q*p.x; by+=q*p.y;
            }
            float det=xx*yy-xy*xy;
            if(det<.005f) { reason="coverage"; return false; }
            xAxis=(yy*bx-xy*by)/det;
            yAxis=(xx*by-xy*bx)/det;
            offset=b-xAxis*a.x-yAxis*a.y;
            float x=(xAxis-Vector2.right).magnitude, y=(yAxis-Vector2.up).magnitude;
            if(skip<0) details=$" xDeviation={x:F3} yDeviation={y:F3} offset={offset.magnitude:F3} correctionY={offset.y:F3}";
            if(x>.4f || y>.4f || offset.magnitude>.26f) { reason="transform"; return false; }
            for(int i=0;i<FitCount;i++)
            {
                if(i==skip) continue;
                float error=Error(i);
                if(error>3) { reason="residual_"+(i+1); return false; }
                score+=error*error;
            }
            return true;
        }

        internal static bool TrainingImproves(float rawMean,float rawWorst,float mean,float worst)
            => mean<=2 && worst<=3 && mean<rawMean && worst<rawWorst;

        void Validate()
        {
            float rawWorst=0;
            int worstId=FitCount;
            for(int i=FitCount;i<Points.Length;i++)
            {
                var target=Direction(expected[i]);
                float raw=Vector3.Angle(Direction(observed[i]),target);
                float corrected=Vector3.Angle(Direction(Map(observed[i])),target);
                if(corrected>Worst) worstId=i;
                Vertical+=Elevation(Direction(observed[i]))-Elevation(target);
                CorrectedVertical+=Elevation(Direction(Map(observed[i])))-Elevation(target);
                RawMean+=raw; Mean+=corrected;
                rawWorst=Mathf.Max(rawWorst,raw); Worst=Mathf.Max(Worst,corrected);
            }
            RawMean/=Points.Length-FitCount; Mean/=Points.Length-FitCount;
            // Never make a usable raw ray worse. Both options must pass the same bounds.
            Vertical/=Points.Length-FitCount;
            CorrectedVertical/=Points.Length-FitCount;
            CandidateMean=Mean;
            CandidateWorst=Worst;
            // A targeted retake cannot confer a strict pass. Only five fresh points can.
            bool rawOk=!SinglePoint && RawMean<=1.25f && rawWorst<=1.75f;
            bool precise=Mean<=1.25f && Worst<=1.75f;
            Correcting=!SinglePoint && precise && Mean<RawMean && (!rawOk || Worst<=rawWorst);
            TrainingOnly=!rawOk && !Correcting && TrainingImproves(RawMean,rawWorst,Mean,Worst);
            Correcting|=TrainingOnly;
            Failed=!Correcting && !rawOk;
            if(Failed) Failure="validation";
            if((TrainingOnly || Failed) && !precise) RetryIndex=worstId;
            if(!Correcting)
            {
                Mean=RawMean; Worst=rawWorst;
                if(!Failed) { xAxis=Vector2.right; yAxis=Vector2.up; offset=Vector2.zero; }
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
