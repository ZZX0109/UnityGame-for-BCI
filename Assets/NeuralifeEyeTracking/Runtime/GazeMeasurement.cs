using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    public sealed class GazeMeasurement
    {
        public int Total { get; private set; }
        public int Valid { get; private set; }
        public double ValidFraction => Total == 0 ? 0 : (double)Valid / Total;
        public double MeanAngle => Valid == 0 ? double.NaN : angleSum / Valid;
        public double MeanOffset => Valid == 0 ? double.NaN : offsetSum / Valid;
        public double RmsStep => pairs==0 ? double.NaN : Math.Sqrt(squaredStep/pairs);
        double squaredStep;
        int pairs;
        GazeFrame previous;
        public double Spread => Valid < 2 ? double.NaN : Math.Sqrt(Math.Max(0, scatter / Valid));
        public double HeadMotion { get; private set; } = double.NaN;
        public double EyeInHeadMotion { get; private set; } = double.NaN;
        double scatter, angleSum, offsetSum;
        Vector2 mean;
        Quaternion? firstHead;
        Vector3 firstRelative;
        readonly List<(double t, Vector3 gaze, Vector3 goal)> series = new List<(double, Vector3, Vector3)>();

        public void Observe(GazeFrame sample, Vector3 target, Transform plane, bool storeTrajectory,
            out double angle, out double offset)
        {
            Total++;
            angle = offset = double.NaN;
            var surface = new Plane(plane.forward, target);
            if (!sample.Valid || !surface.Raycast(sample.Ray, out float distance)) { previous=default; return; }
            if(previous.Valid && sample.Source==previous.Source && sample.Time>previous.Time && sample.Time-previous.Time<=.15)
            {
                double step=FixationDetector.Angle(previous.Ray.direction,sample.Ray.direction);
                squaredStep+=step*step;
                pairs++;
            }
            previous=sample;
            Vector3 ideal = (target - sample.Ray.origin).normalized;
            if (ideal.sqrMagnitude < .99f) return;
            Vector3 hit = sample.Ray.GetPoint(distance);
            angle = FixationDetector.Angle(sample.Ray.direction, ideal);
            offset = Vector3.Distance(hit, target);
            Valid++; angleSum += angle; offsetSum += offset;
            var residual = Quaternion.Inverse(Quaternion.LookRotation(ideal, plane.up)) * sample.Ray.direction;
            Vector2 v = Mathf.Rad2Deg * new Vector2(Mathf.Atan2(residual.x, residual.z), Mathf.Atan2(residual.y, residual.z));
            var delta = v - mean;
            mean += delta / Valid;
            scatter += Vector2.Dot(delta, v - mean);
            if (storeTrajectory) series.Add((sample.Time, sample.Ray.direction, ideal));
            if (sample.Source != GazeSource.OpenXREye || !sample.HeadTracked) return;
            var relative = Quaternion.Inverse(sample.Head.rotation) * sample.Ray.direction;
            if (!firstHead.HasValue)
            {
                firstHead = sample.Head.rotation; firstRelative = relative;
                HeadMotion = EyeInHeadMotion = 0;
            }
            HeadMotion = Math.Max(HeadMotion, Quaternion.Angle(firstHead.Value, sample.Head.rotation));
            EyeInHeadMotion = Math.Max(EyeInHeadMotion, Vector3.Angle(firstRelative, relative));
        }

        // Estimate delayed following on a uniform lag grid using the actual sample times.
        // Exclude the first 500 ms for every candidate and never interpolate across long gaps.
        public double? LagSeconds()
        {
            if (series.Count < 30 || series[series.Count - 1].t - series[0].t < 1) return null;
            if (!series.Exists(v => Vector3.Angle(series[0].goal, v.goal) > 2) ||
                !series.Exists(v => Vector3.Angle(series[0].gaze, v.gaze) > 1)) return null;
            double best = double.MaxValue;
            double? lag = null;
            for (int step = 0; step <= 50; step++)
            {
                int j = 0, count = 0;
                double sum = 0;
                foreach (var s in series)
                {
                    if (s.t - series[0].t < .5) continue;
                    double t = s.t - step * .01;
                    while (j + 1 < series.Count - 1 && series[j + 1].t < t) j++;
                    var a = series[j]; var b = series[j + 1];
                    if (b.t <= a.t || b.t - a.t > .1 || t < a.t || t > b.t) continue;
                    var goal = Vector3.Lerp(a.goal, b.goal, (float)((t - a.t) / (b.t - a.t))).normalized;
                    sum += (goal - s.gaze).sqrMagnitude;
                    count++;
                }
                if (count >= 15 && count >= series.Count * .4 && sum / count < best)
                { best = sum / count; lag = step * .01; }
            }
            return lag;
        }

        public string Report(bool pursuit)
        {
            string N(double v) => GazeLog.Number(v);
            string s = $"n={Valid}/{Total};valid_fraction={N(ValidFraction)};mean_deg={N(MeanAngle)};mean_m={N(MeanOffset)};spread_deg={N(Spread)};head_range_deg={N(HeadMotion)};eye_in_head_deg={N(EyeInHeadMotion)}";
            s+=";rms_step_deg="+N(RmsStep);
            return pursuit ? s + ";lag_s=" + N(LagSeconds() ?? double.NaN) : s;
        }
    }
}
