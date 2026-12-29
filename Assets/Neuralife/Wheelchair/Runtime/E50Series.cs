using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Offline only. Empty numeric columns stay null. There is deliberately no device connection,
    // inference of joystick positions from motion, or conversion from command to observation.
    public sealed class E50Series
    {
        public const string Header = "trial_id,source,clock,t_us,period_us,valid,gear,stick_x,stick_y,cmd_v_m_s,cmd_yaw_deg_s,v_m_s,yaw_rate_deg_s,x_m,z_m,yaw_deg,reference,conditions";
        public struct Sample
        {
            public long TimeUs;
            public bool Valid;
            public int? Gear;
            public float? XAxis,YAxis,CommandSpeed,CommandYaw,Speed,YawRate,X,Z,Heading;
        }

        public string Trial { get; private set; }
        public string Source { get; private set; }
        public string Clock { get; private set; }
        public long PeriodUs { get; private set; }
        public string Reference { get; private set; }
        public string Conditions { get; private set; }
        public int GapCount { get; private set; }
        public int InvalidCount { get; private set; }
        public readonly List<Sample> Samples = new List<Sample>();

        static float? Optional(string value, int line)
        {
            if (value.Length==0) return null;
            if (!float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out float f) ||
                float.IsNaN(f) || float.IsInfinity(f))
                throw new InvalidDataException($"Invalid number at line {line}");
            return f;
        }

        static long Time(string value,int line)
        {
            if (!long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var t))
                throw new InvalidDataException($"Bad clock at line {line}");
            return t;
        }

        public static E50Series Read(TextReader reader)
        {
            if (reader.ReadLine()!=Header) throw new InvalidDataException("Expected E50 motion CSV with explicit SI / degree / microsecond units");
            var data = new E50Series();
            string row;
            while ((row=reader.ReadLine())!=null)
            {
                var r = row.Split(',');
                int line = data.Samples.Count+2;
                if (r.Length!=18 || !bool.TryParse(r[5],out bool valid))
                    throw new InvalidDataException($"Invalid data at line {line}");
                var period=Time(r[4],line);
                if (line==2)
                {
                    if (string.IsNullOrWhiteSpace(r[0]) || string.IsNullOrWhiteSpace(r[2]) ||
                        string.IsNullOrWhiteSpace(r[16]) || string.IsNullOrWhiteSpace(r[17]) ||
                        (r[1]!="device" && r[1]!="video" && r[1]!="simulated" && r[1]!="replay") || period==0)
                        throw new InvalidDataException("Missing trial, provenance, clock, period, reference or conditions");
                    data.Trial=r[0]; data.Source=r[1]; data.Clock=r[2]; data.PeriodUs=period;
                    data.Reference=r[16]; data.Conditions=r[17];
                }
                else if (r[0]!=data.Trial || r[1]!=data.Source || r[2]!=data.Clock || period!=data.PeriodUs ||
                         r[16]!=data.Reference || r[17]!=data.Conditions)
                    throw new InvalidDataException($"Mixed trial or observation conditions at line {line}");
                var a=new Sample {
                    TimeUs=Time(r[3],line), Valid=valid,
                    XAxis=Optional(r[7],line), YAxis=Optional(r[8],line),
                    CommandSpeed=Optional(r[9],line), CommandYaw=Optional(r[10],line),
                    Speed=Optional(r[11],line), YawRate=Optional(r[12],line),
                    X=Optional(r[13],line), Z=Optional(r[14],line), Heading=Optional(r[15],line)
                };
                if (r[6].Length!=0)
                {
                    var gear=Time(r[6],line);
                    if (gear<1 || gear>5) throw new InvalidDataException($"Out-of-range gear at line {line}");
                    a.Gear=(int)gear;
                }
                if (a.XAxis < -1 || a.XAxis > 1 || a.YAxis < -1 || a.YAxis > 1 ||
                    a.X.HasValue!=a.Z.HasValue || a.XAxis.HasValue!=a.YAxis.HasValue)
                    throw new InvalidDataException($"Missing coordinate or non-normalized joystick at line {line}");
                if (data.Samples.Count>0)
                {
                    long delta=a.TimeUs-data.Samples[data.Samples.Count-1].TimeUs;
                    if (delta<=0) throw new InvalidDataException($"Non-monotonic clock at line {line}");
                    if (delta>1.5*period) data.GapCount++;
                }
                if (!valid) data.InvalidCount++;
                data.Samples.Add(a);
            }
            if (data.Samples.Count==0) throw new InvalidDataException("No motion samples");
            return data;
        }

        public sealed class Difference
        {
            public int Pairs, Positions, Headings, Speeds, YawRates, GearConflicts;
            public double PositionSq, HeadingSq, SpeedSq, YawRateSq;
            public double? LastPositionM;
            public static double? Rms(double sum, int count) => count==0 ? (double?)null : Math.Sqrt(sum/count);
        }

        // Explicit clock offset converts the comparison series to this series' time domain.
        // Only nearest, valid, unused observations within the supplied tolerance can be paired.
        public Difference Compare(E50Series other,long offsetUs,long toleranceUs)
        {
            if (Reference!=other.Reference || Conditions!=other.Conditions || toleranceUs<0)
                throw new InvalidDataException("Reference and measurement conditions must match. Tolerance must be non-negative.");
            var diff=new Difference();
            // Do not consume a valid neighbour when the nearest timestamp is
            // invalid. Retain the original sequence for audit and gap counts.
            var valid=other.Samples.FindAll(sample=>sample.Valid);
            int index=0;
            foreach (var a in Samples)
            {
                if (!a.Valid || index==valid.Count) continue;
                decimal target=(decimal)a.TimeUs-offsetUs;
                decimal Distance(int n) => Math.Abs(target-valid[n].TimeUs);
                while (index+1<valid.Count && Distance(index+1)<Distance(index)) index++;
                if (Distance(index)>toleranceUs) continue;
                var b=valid[index++];
                if (a.Gear.HasValue && b.Gear.HasValue && a.Gear!=b.Gear)
                {
                    diff.GearConflicts++;
                    continue;
                }
                diff.Pairs++;
                double Sq(double x) => x*x;
                if (a.X.HasValue && b.X.HasValue)
                {
                    double sq=Sq((double)a.X.Value-b.X.Value)+Sq((double)a.Z.Value-b.Z.Value);
                    diff.Positions++; diff.PositionSq+=sq; diff.LastPositionM=Math.Sqrt(sq);
                }
                if (a.Heading.HasValue && b.Heading.HasValue)
                {
                    diff.Headings++; diff.HeadingSq+=Sq(Mathf.DeltaAngle(a.Heading.Value,b.Heading.Value));
                }
                if (a.Speed.HasValue && b.Speed.HasValue)
                {
                    diff.Speeds++; diff.SpeedSq+=Sq((double)a.Speed.Value-b.Speed.Value);
                }
                if (a.YawRate.HasValue && b.YawRate.HasValue)
                {
                    diff.YawRates++; diff.YawRateSq+=Sq((double)a.YawRate.Value-b.YawRate.Value);
                }
            }
            return diff;
        }
    }
}
