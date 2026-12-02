using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Feedback
{
    /// <summary>Kind of feedback event a cue maps to.</summary>
    public enum FeedbackChannel
    {
        Visual = 0,
        Audio = 1,
    }

    /// <summary>
    /// Experiment parameters for the feedback layer: the injected impairments
    /// and their defaults. Pure experiment configuration — nothing here
    /// measures the real system; all values are applied to outgoing cues only.
    /// </summary>
    [Serializable]
    public struct FeedbackExperimentParams
    {
        /// <summary>Constant cue latency (seconds, >= 0).</summary>
        public float LatencySeconds;
        /// <summary>Peak cue-time jitter (seconds, 0 = deterministic cue times).</summary>
        public float JitterSeconds;
        /// <summary>Spatial offset applied to visual cue positions (metres).</summary>
        public Vector3 SpatialOffsetMetres;
        /// <summary>Visual cue gain (0..1 dimming; 1 = full intensity).</summary>
        public float VisualGain;
        /// <summary>Audio cue gain (0..1; 1 = full volume).</summary>
        public float AudioGain;

        public static FeedbackExperimentParams Default() => new FeedbackExperimentParams
        {
            LatencySeconds = 0f,
            JitterSeconds = 0f,
            SpatialOffsetMetres = Vector3.zero,
            VisualGain = 1f,
            AudioGain = 1f,
        };
    }

    /// <summary>An outgoing feedback cue after parameter application.</summary>
    public struct FeedbackCue
    {
        public FeedbackChannel Channel;
        /// <summary>Cue intensity after gain (0..1).</summary>
        public float Intensity;
        /// <summary>Scheduled delivery time = input time + latency + jitter sample (seconds).</summary>
        public double ScheduledTime;
        /// <summary>Visual cue position after spatial offset (input frame).</summary>
        public Vector3 Position;
    }

        /// <summary>
    /// A recorded cue delivery (rework r2): separates the three timing
    /// ledgers - requested (nominal schedule), injected (the jitter sample
    /// actually drawn) and observed (the deterministic sink's delivery
    /// stamp) - plus the cue payload.
    /// </summary>
    public sealed class RecordedDelivery
    {
        public FeedbackChannel Channel;
        /// <summary>Source event time the cue reacts to (seconds).</summary>
        public double SourceTime;
        /// <summary>SourceTime + configured latency + configured jitter bound (nominal schedule).</summary>
        public double RequestedTime;
        /// <summary>The injected jitter sample actually drawn for this cue (seconds, signed).</summary>
        public float InjectedJitter;
        /// <summary>SourceTime + latency + injected jitter (the schedule handed to the sink).</summary>
        public double InjectedTime;
        /// <summary>The deterministic sink's actual delivery stamp (seconds).</summary>
        public double ObservedTime;
        /// <summary>ObservedTime - SourceTime: the TOTAL experienced latency.</summary>
        public double TotalLatency;
        /// <summary>ObservedTime - InjectedTime: delivery error beyond the injection (0 for the recording sink).</summary>
        public double DeliveryError;
        public float Intensity;
        public Vector3 Position;
    }

    /// <summary>
    /// Deterministic recording delivery sink (rework r2): cues emitted by the
    /// runtime are queued and delivered in strict scheduled-time order
    /// whenever the caller advances the clock. Delivery stamps are exact (no
    /// transport error) so DeliveryError isolates host-side lateness in real
    /// integrations; here it stays 0 and TotalLatency equals the injected
    /// schedule minus source time.
    /// </summary>
    public sealed class RecordingDeliverySink
    {
        private readonly List<RecordedDelivery> _delivered = new List<RecordedDelivery>();
        private readonly List<RecordedDelivery> _pending = new List<RecordedDelivery>();

        public IReadOnlyList<RecordedDelivery> Delivered => _delivered;
        public int PendingCount => _pending.Count;

        public void Enqueue(FeedbackChannel channel, Vector3 position, float intensity,
            double sourceTime, double requestedTime, double injectedTime, float injectedJitter)
        {
            _pending.Add(new RecordedDelivery
            {
                Channel = channel, Position = position, Intensity = intensity,
                SourceTime = sourceTime, RequestedTime = requestedTime,
                InjectedTime = injectedTime, InjectedJitter = injectedJitter,
                ObservedTime = injectedTime, DeliveryError = 0.0,
                TotalLatency = injectedTime - sourceTime,
            });
        }

        /// <summary>Delivers every cue whose injected schedule is due (<= now), in scheduled order.
        /// r3 review: ObservedTime records the ACTUAL now at delivery, not
        /// the injected schedule — a late DeliverDue call shows up as
        /// DeliveryError = now − InjectedTime (host-side lateness made
        /// visible), while a punctual call keeps it 0. TotalLatency stays
        /// ObservedTime − SourceTime, so it now also carries the lateness.</summary>
        public int DeliverDue(double now)
        {
            if (!IsFinite(now))
                throw new ArgumentOutOfRangeException(nameof(now), "delivery clock must be finite");
            _pending.Sort((a, b) => a.InjectedTime.CompareTo(b.InjectedTime));
            int delivered = 0;
            for (int i = 0; i < _pending.Count; )
            {
                if (_pending[i].InjectedTime > now) { i++; continue; }
                var d = _pending[i];
                d.ObservedTime = now;                      // the ACTUAL tick, not the schedule
                d.DeliveryError = now - d.InjectedTime;    // host-side lateness (0 when punctual)
                d.TotalLatency = d.ObservedTime - d.SourceTime;
                _delivered.Add(d);
                _pending.RemoveAt(i);
                delivered++;
            }
            return delivered;
        }

        static bool IsFinite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
    }

/// <summary>
    /// H16-101: visual/audio feedback layer with latency, jitter and spatial
    /// offset experiment parameters.
    ///
    /// Deterministic scenario layer: cues enter with their source time and
    /// position; the runtime applies the configured latency, a seeded
    /// reproducible jitter sample and the spatial offset, and reports the
    /// cue with its scheduled delivery time and post-gain intensity. Jitter
    /// uses an explicit seed so experiments are reproducible; parameter
    /// changes are validated (negative latency/jitter, NaN positions and
    /// out-of-range gains are refused, prior configuration preserved).
    ///
    /// Feedback-only: never reads or mutates measurement, control or contact
    /// state; no .Time/.Input usage; cue timing is caller-supplied.
    /// </summary>
    public sealed class GLMH16101Runtime
    {
        private FeedbackExperimentParams _params = FeedbackExperimentParams.Default();
        private System.Random _rng = new System.Random(0);
        private int _seed;
        private readonly RecordingDeliverySink _sink = new RecordingDeliverySink();

        /// <summary>Rework r2: the deterministic recording sink. Every emitted cue is enqueued into it with its injected jitter sample.</summary>
        public RecordingDeliverySink Sink => _sink;

        /// <summary>The injected jitter sample of the most recent emit (for ledgered comparison).</summary>
        public float LastInjectedJitter { get; private set; }

        /// <summary>Active experiment parameters (read-only snapshot).</summary>
        public FeedbackExperimentParams Params => _params;

        /// <summary>
        /// Applies new experiment parameters. Returns false and keeps the
        /// prior configuration when any value is invalid (negative
        /// latency/jitter, non-finite offset, gains outside 0..1).
        /// Re-seeds jitter when the seed differs.
        /// </summary>
        public bool ApplyParams(FeedbackExperimentParams p, int jitterSeed)
        {
            if (p.LatencySeconds < 0f || float.IsNaN(p.LatencySeconds) || float.IsInfinity(p.LatencySeconds))
                return false;
            if (p.JitterSeconds < 0f || float.IsNaN(p.JitterSeconds) || float.IsInfinity(p.JitterSeconds))
                return false;
            if (p.VisualGain < 0f || p.VisualGain > 1f || float.IsNaN(p.VisualGain)) return false;
            if (p.AudioGain < 0f || p.AudioGain > 1f || float.IsNaN(p.AudioGain)) return false;
            if (!IsFinite(p.SpatialOffsetMetres)) return false;

            bool seedChanged = _seed != jitterSeed;
            _params = p;
            if (seedChanged || _rng == null)
            {
                _seed = jitterSeed;
                _rng = new System.Random(jitterSeed);
            }
            return true;
        }

        /// <summary>
        /// Emits a visual cue: applies gain, latency, jitter and spatial offset.
        /// </summary>
        public FeedbackCue EmitVisual(Vector3 position, double sourceTime)
        {
            return Emit(FeedbackChannel.Visual, position, sourceTime, _params.VisualGain);
        }

        /// <summary>
        /// Emits an audio cue: applies gain, latency and jitter (no spatial
        /// offset — audio position is not part of this contract).
        /// </summary>
        public FeedbackCue EmitAudio(double sourceTime)
        {
            return Emit(FeedbackChannel.Audio, Vector3.zero, sourceTime, _params.AudioGain);
        }

        private FeedbackCue Emit(FeedbackChannel channel, Vector3 position, double sourceTime, float gain)
        {
            if (double.IsNaN(sourceTime) || double.IsInfinity(sourceTime))
                throw new ArgumentException("source time must be finite");
            float jitter = SampleJitter();
            LastInjectedJitter = jitter;
            double injectedTime = sourceTime + _params.LatencySeconds + jitter;
            double requestedTime = sourceTime + _params.LatencySeconds + _params.JitterSeconds;
            var cue = new FeedbackCue
            {
                Channel = channel,
                Intensity = gain,
                ScheduledTime = injectedTime,
                Position = channel == FeedbackChannel.Visual
                    ? position + _params.SpatialOffsetMetres
                    : position,
            };
            // Rework r2: ledger the cue into the deterministic recording sink
            // when the Host attached one.
            _sink?.Enqueue(channel, cue.Position, cue.Intensity,
                sourceTime, requestedTime, injectedTime, jitter);
            return cue;
        }

        /// <summary>Reproducible uniform jitter sample in [-J, +J] (0 when J = 0).</summary>
        private float SampleJitter()
        {
            if (_params.JitterSeconds <= 0f) return 0f;
            double u = _rng.NextDouble() * 2.0 - 1.0; // [-1, 1]
            return (float)(u * _params.JitterSeconds);
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }
}
