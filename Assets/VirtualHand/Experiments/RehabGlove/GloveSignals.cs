using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public enum SampleStatus { Missing, Fresh, Stale, Disconnected, Invalid }

    public static class SampleGate
    {
        public static SampleStatus Check(bool read, GloveFrame frame, GloveFrame last, SeatedHandSide side,
            double now, double age, bool connected)
        {
            if (!double.IsFinite(now) || !double.IsFinite(age) || age <= 0) return SampleStatus.Invalid;
            if (!read) return !connected ? SampleStatus.Disconnected :
                last != null && now - last.TimeS > age ? SampleStatus.Stale : SampleStatus.Missing;
            if (frame == null || frame.Hand != side || !frame.Sane() || frame.Mirror ||
                frame.TimeS > now + .001 || frame.ReceivedS > now + .001) return SampleStatus.Invalid;
            if (now - frame.TimeS > age || last != null && (frame.TimeS <= last.TimeS ||
                frame.Sequence > 0 && frame.Sequence <= last.Sequence)) return SampleStatus.Stale;
            return SampleStatus.Fresh;
        }
    }

    // Adapter boundary for already decoded, normalized observations. No transport or device writes.
    // Each hand is a bounded FIFO. Producer threads never touch a Unity object.
    public sealed class ReadOnlyGlove : IGloveDataSource
    {
        readonly Queue<GloveFrame>[] pending = { new(), new() };
        readonly long[] last = new long[2];
        readonly double[] stamps = new double[2];
        readonly int capacity;
        public string Name { get; }
        volatile bool connected;
        public bool IsConnected => connected;
        public GloveProvenance Provenance => GloveProvenance.Measured;
        public int Overwrites { get; private set; }
        public int Peak { get; private set; }
        public int Epoch { get; private set; }
        public int Rejected { get; private set; }
        public string LatestIssue { get; private set; } = "";
        public int Pending { get { lock(pending) return Math.Max(pending[0].Count,pending[1].Count); } }
        public ReadOnlyGlove(string name, int capacity = 512)
        {
            Name = name;
            this.capacity = capacity > 1 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));
        }
        public void Connect()
        {
            lock (pending)
            {
                if (connected) return;
                Epoch++;
                Array.Clear(last, 0, 2);
                connected = true;
            }
        }
        public void Discard() { lock (pending) foreach (var q in pending) q.Clear(); }
        public void Disconnect() { lock (pending) { connected = false; Discard(); } }
        bool Reject(string reason) { Rejected++; LatestIssue = reason; return false; }
        public bool Submit(GloveFrame f)
        {
            lock(pending)
            {
                if (!connected) return Reject("disconnected");
                if (f == null || f.SourceId != Name || f.Hand != SeatedHandSide.Left && f.Hand != SeatedHandSide.Right)
                    return Reject("source");
                int i = f.Hand == SeatedHandSide.Left ? 0 : 1;
                var q = pending[i];
                bool invalid = (f.Role!="input" && f.Role!="capture") || !f.Sane() || f.Mirror || f.Provenance != Provenance || f.Sequence <= 0 ||
                    f.ReceivedS < f.TimeS || f.TimeS < 0 || f.Epoch != 0 && f.Epoch != Epoch;
                if (!invalid && last[i] == f.Sequence) return Reject("duplicate");
                string fault = invalid ? "invalid" : last[i] != 0 && (f.Sequence < last[i] || f.TimeS <= stamps[i]) ?
                    "order" : last[i] != 0 && f.Sequence != last[i]+1 ? "missing" : "";
                var copy = invalid ? GloveFrame.Neutral(f.Hand, double.IsFinite(f.TimeS)?f.TimeS:0, Provenance, Name) : f.Clone();
                copy.Sequence = f.Sequence; copy.Epoch = Epoch;
                if (invalid) copy.ValidMask = 0;
                if (fault == "missing") { copy.MissingFrom = last[i]+1; copy.MissingTo = f.Sequence-1; }
                if (q.Count >= capacity)
                {
                    copy.MissingFrom = q.Peek().Sequence; copy.MissingTo = last[i];
                    Overwrites += q.Count; q.Clear(); fault = "overflow";
                }
                // Before the first valid connection sample there is no hold to invalidate.
                if (invalid && last[i] == 0) return Reject("invalid");
                copy.Fault = fault;
                q.Enqueue(copy); Peak = Math.Max(Peak,q.Count);
                if (!invalid && f.Sequence > last[i] && (last[i]==0 || stamps[i]<f.TimeS))
                { last[i]=f.Sequence; stamps[i]=f.TimeS; }
                return fault == "" || Reject(fault);
            }
        }
        public bool TryReadFrame(SeatedHandSide hand, double now, out GloveFrame frame)
        {
            lock (pending)
            {
                var q = pending[hand == SeatedHandSide.Left ? 0 : 1];
                frame = q.Count==0 ? null : q.Dequeue();
                return frame != null;
            }
        }
    }

    public static class CalibrationStore
    {
        public static FitProfile Copy(FitProfile f) => f == null ? null : new FitProfile
        {
            key=f.key, version=f.version, open=(float[])f.open?.Clone(), closed=(float[])f.closed?.Clone(),
            middle=(float[])f.middle?.Clone()
        };
        public static FitProfile Commit(string path,string key,FitProfile draft)=>Save(path,key,draft,false);
        internal static FitProfile CommitOptical(string path,string key,FitProfile draft)=>Save(path,key,draft,true);
        static FitProfile Save(string path,string key,FitProfile draft,bool optical)
        {
            // A smaller optical excursion can still be valid. Valid() requires >=0.25 span on every finger.
            if (draft==null || !draft.Valid(key) || Array.Exists(draft.open,x=>x>.35f) ||
                (!optical && Array.Exists(draft.closed,x=>x<.55f)))
                throw new InvalidDataException("标定跨度不足");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".part";
            try
            {
                File.WriteAllText(temp,JsonUtility.ToJson(draft,true));
                var saved=JsonUtility.FromJson<FitProfile>(File.ReadAllText(temp));
                if (!saved.Valid(key) || saved.version!=draft.version || JsonUtility.ToJson(saved)!=JsonUtility.ToJson(draft))
                    throw new InvalidDataException("标定文件回读失败");
                if(File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
                return saved;
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }

    [Serializable]
    public sealed class FitProfile
    {
        public string key, version;
        public float[] open, closed;
        public float[] middle = { .46f, .50f, .53f, .54f, .55f };
        public bool Valid(string expected)
        {
            if (key != expected || string.IsNullOrEmpty(version) || open?.Length != 5 || closed?.Length != 5 || middle?.Length != 5) return false;
            for (int i = 0; i < 5; i++) if (!(open[i] >= 0 && closed[i] <= 1 && closed[i] - open[i] >= .25f &&
                middle[i] >= .1f && middle[i] <= .9f)) return false;
            return true;
        }
        public float Normalize(int i, float x) => Mathf.InverseLerp(open[i], closed[i], x);
        public static float Response(float x, float mid)
        {
            x = Mathf.Clamp01(x);
            return x < .5f ? x * 2 * mid : mid + (x * 2 - 1) * (1 - mid);
        }
        public static void Map(float[] input, float[] output, FitProfile fit)
        {
            for (int i = 0; i < 5; i++)
            {
                float x = Mathf.Clamp01(input[i]), mid = fit?.middle[i] ?? .5f;
                float t = Response(x, mid);
                int j = i * 4;
                output[j] = t * (i == 0 ? .55f : .70f);
                output[j + 1] = Mathf.SmoothStep(0, i == 0 ? .58f : .83f, t);
                output[j + 2] = output[j + 1] * .68f;
                output[j + 3] = i == 0 ? .5f + .38f * t : .5f + (i - 2) * .035f * (1 - t);
            }
        }
    }

    public sealed class CalibrationWindow
    {
        readonly float[] sum = new float[5], low = new float[5], high = new float[5];
        int count;
        double start, last;
        string id;
        public bool Add(GloveFrame frame, out float[] mean)
        {
            mean = null;
            if (frame == null || !frame.Sane() || frame.Mirror) { count = 0; return false; }
            string key = frame.SourceId + frame.Hand + frame.Provenance;
            if (count == 0 || frame.TimeS <= last || frame.TimeS - last > .15 || key != id)
            {
                start = frame.TimeS; count = 0; id = key;
                Array.Clear(sum, 0, 5); Array.Copy(frame.Bend, low, 5); Array.Copy(frame.Bend, high, 5);
            }
            last = frame.TimeS;
            for (int i = 0; i < 5; i++)
            {
                float v = frame.Bend[i];
                sum[i] += v; low[i] = Mathf.Min(low[i], v); high[i] = Mathf.Max(high[i], v);
                if (high[i] - low[i] > .04f) { count = 0; return false; }
            }
            if (++count < 15 || last - start < .65) return false;
            mean = new float[5];
            for (int i = 0; i < 5; i++) mean[i] = sum[i] / count;
            count = 0;
            return true;
        }
    }
}
