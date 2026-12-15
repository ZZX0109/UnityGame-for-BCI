using System;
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
    public sealed class ReadOnlyGlove : IGloveDataSource
    {
        readonly GloveFrame[] pending = new GloveFrame[2];
        public string Name { get; }
        volatile bool connected;
        public bool IsConnected => connected;
        public GloveProvenance Provenance => GloveProvenance.Measured;
        public int Overwrites { get; private set; }
        public ReadOnlyGlove(string name) { Name = name; }
        public void Connect() { lock (pending) connected = true; }
        public void Disconnect() { lock (pending) { connected = false; Array.Clear(pending, 0, 2); } }
        public bool Submit(GloveFrame f)
        {
            if (f == null || !f.Sane() || f.Mirror || f.Provenance != Provenance || f.SourceId != Name ||
               f.Sequence <= 0 || f.ReceivedS < f.TimeS || (f.Hand != SeatedHandSide.Left && f.Hand != SeatedHandSide.Right)) return false;
            lock (pending)
            {
                if (!IsConnected) return false;
                int i = f.Hand == SeatedHandSide.Left ? 0 : 1;
                if (pending[i] != null) { if (pending[i].Sequence >= f.Sequence) return false; Overwrites++; }
                pending[i] = f.Clone();
                return true;
            }
        }
        public bool TryReadFrame(SeatedHandSide hand, double now, out GloveFrame frame)
        {
            lock (pending)
            {
                int i = hand == SeatedHandSide.Left ? 0 : 1;
                frame = pending[i]; pending[i] = null;
                return frame != null;
            }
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
