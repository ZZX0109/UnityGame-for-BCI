using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Neuralife.EyeTracking
{
    // One local monotonic clock for gaze, hand and trial events. Sensor time, if present, stays separate.
    public sealed class GazeLog : IDisposable
    {
        const string Header = "time_s,task,event,source,valid,status,origin_x,origin_y,origin_z,dir_x,dir_y,dir_z,head_tracked,head_x,head_y,head_z,head_qx,head_qy,head_qz,head_qw,target_id,point_x,point_y,point_z,dwell_s,expected_id,stimulus_x,stimulus_y,stimulus_z,error_deg,offset_m,hand,hand_source,object_id,source_time_s,result";
        const string Derived = ",filter,filtered_dx,filtered_dy,filtered_dz,raw_target,raw_hit_x,raw_hit_y,raw_hit_z,world_deg_s,eye_in_head_deg_s,dispersion_deg,ivt,idt,rapid_candidate,locked_target,transition,saccade_candidate_s,saccade_candidate_deg,recovery_s";
        public string FilePath { get; private set; }
        public string Error { get; private set; }
        StreamWriter writer;
        int buffered;
        readonly StringBuilder line = new StringBuilder(440);
        public GazeLog(string lab, string folder = null)
        {
            try
            {
                studyPrecision=lab.StartsWith("Eye01",StringComparison.Ordinal);
                folder ??= Path.Combine(Application.persistentDataPath, "EyeLab");
                Directory.CreateDirectory(folder);
                FilePath = Path.Combine(folder, lab + "_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") +
                    "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".csv");
                writer = new StreamWriter(new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                writer.WriteLine(Header+Derived);
                Debug.Log("[EyeLab] CSV " + FilePath);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Fail(e); }
        }

        internal static string EyeStamp(double t) => double.IsFinite(t)?t.ToString("R",CultureInfo.InvariantCulture):"";
        public static string Number(double n) => double.IsNaN(n) || double.IsInfinity(n) ? "" : n.ToString("0.######", CultureInfo.InvariantCulture);
        void Field(string value)
        {
            line.Append(',');
            if (string.IsNullOrEmpty(value)) return;
            line.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
        }
        readonly bool studyPrecision;
        void Scalar(double value) => line.Append(',').Append(studyPrecision?EyeStamp(value):Number(value));
        void Point(Vector3? point)
        {
            if (!point.HasValue) { line.Append(",,,"); return; }
            var p = point.Value;
            Scalar(p.x); Scalar(p.y); Scalar(p.z);
        }
        public void Write(GazeFrame frame, string task, string kind, string hit = null, Vector3? point = null,
            double dwell = 0, string expected = null, Vector3? stimulus = null, double angle = double.NaN,
            double offset = double.NaN, string hand = null, string handSource = null, string objectId = null,
            double sourceTime = double.NaN, string result = null, GazeProcessing processing = null)
        {
            if (writer == null) return;
            line.Clear();
            line.Append(studyPrecision?EyeStamp(frame.Time):Number(frame.Time)); Field(task); Field(kind); Field(frame.Source.ToString());
            Scalar(frame.Valid ? 1 : 0); Field(frame.Status);
            Point(frame.Valid ? frame.Ray.origin : (Vector3?)null);
            Point(frame.Valid ? frame.Ray.direction : (Vector3?)null);
            Scalar(frame.HeadTracked ? 1 : 0); Point(frame.Head.position);
            var q = frame.Head.rotation;
            Scalar(q.x); Scalar(q.y); Scalar(q.z); Scalar(q.w);
            Field(hit); Point(point); Scalar(dwell); Field(expected); Point(stimulus);
            Scalar(angle); Scalar(offset); Field(hand); Field(handSource); Field(objectId);
            // Preserve clock identity. Rounding to display precision can merge distinct updates.
            double stamp=kind=="sample"?frame.InputTime:sourceTime;
            line.Append(',');
            if(!double.IsNaN(stamp) && !double.IsInfinity(stamp))
                line.Append(stamp.ToString("R",CultureInfo.InvariantCulture));
            Field(result);
            if(processing==null) line.Append(',',19);
            else
            {
                var d=processing.detector;
                Field(processing.filter.mode.ToString());
                Point(frame.Valid?processing.Interaction.direction:(Vector3?)null);
                Field(processing.RawTarget); Point(processing.RawPoint);
                Scalar(d.WorldSpeed); Scalar(d.RelativeSpeed); Scalar(d.Dispersion);
                Scalar(d.Ivt?1:0); Scalar(d.Idt?1:0); Scalar(d.RapidCandidate?1:0);
                Field(processing.LockedTarget);
                string transition=d.Lost?"Lost":d.Recovered?"Recovered":d.Gap?"Gap":"";
                if(processing.LockChanged) transition+=(transition.Length>0?"|":"")+
                    (processing.LockedTarget==null?"Unlock":"Lock");
                Field(transition);
                Scalar(d.SaccadeCandidateEnded?d.SaccadeSeconds:double.NaN);
                Scalar(d.SaccadeCandidateEnded?d.SaccadeDegrees:double.NaN);
                Scalar(d.Recovered?d.RecoverySeconds:double.NaN);
            }
            try
            {
                writer.WriteLine(line.ToString());
                if (++buffered >= 90 || (kind != "sample" && kind != "heat_voxel" && kind!="wrist")) { writer.Flush(); buffered = 0; }
            }
            catch (IOException e) { Fail(e); }
        }
        void Fail(Exception e)
        {
            Error = e.Message;
            Debug.LogError("[EyeLab] CSV: " + Error);
            Dispose();
        }
        public void Dispose()
        {
            try { writer?.Dispose(); } catch (IOException e) { Error = e.Message; }
            writer = null;
        }
    }
}
