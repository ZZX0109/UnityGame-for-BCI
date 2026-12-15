using System;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    /// <summary>
    /// One monotone clock per run. Only the owning physics step advances it.
    /// A pause requires no calls and leaves the current command in place.
    /// </summary>
    public sealed class EegTimeline
    {
        readonly EegRecording _recording;
        double _roundoff;
        public double Position { get; private set; }
        public EegDecision Current { get; private set; }
        public int ReceivedCount { get; private set; }
        public int SkippedCount { get; private set; }
        public bool Finished => Position >= _recording.Duration;

        public EegTimeline(EegRecording recording)
        {
            _recording = recording ?? throw new ArgumentNullException(nameof(recording));
        }

        public void Reset()
        {
            Position = _roundoff = 0d;
            ReceivedCount = SkippedCount = 0;
            Current = null;
        }

        public void Advance(double deltaSeconds, Action<EegDecision> skipped = null)
        {
            if (!(deltaSeconds >= 0d) || double.IsInfinity(deltaSeconds))
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            if (Finished) return;

            // Compensate for accumulating thousands of fixed steps at 0.5x to 2x.
            if (deltaSeconds > 0d)
            {
                double step = deltaSeconds - _roundoff;
                double next = Position + step;
                _roundoff = (next - Position) - step;
                Position = Math.Min(next, _recording.Duration);
            }

            if (Current != null && Current.End <= Position) Current = null;
            while (ReceivedCount < _recording.Count)
            {
                EegDecision next = _recording.Decisions[ReceivedCount];
                if (next.Time > Position) break;
                ReceivedCount++;
                // The reader guarantees disjoint half-open intervals. At most
                // one decision crossed by this step can still be valid.
                if (next.End > Position)
                    Current = next;
                else
                {
                    SkippedCount++;
                    skipped?.Invoke(next);
                }
            }
        }
    }
}
