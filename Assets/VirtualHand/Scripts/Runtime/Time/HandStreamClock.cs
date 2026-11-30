using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.StreamTime
{
    /// <summary>
    /// GLM-H18-024: injectable monotonic clock for hand-stream consumers.
    /// Implementations return strictly monotonic non-negative seconds; the
    /// canonical timestamps of the frozen H18 payload are never touched.
    /// </summary>
    public interface IHandStreamClock
    {
        /// <summary>Monotonic non-negative seconds since this clock's epoch.</summary>
        double Now { get; }
    }

    /// <summary>
    /// Manual clock for deterministic tests: the test advances time in exact
    /// steps, so timeout, reset and no-callback paths need no sleeping and no
    /// runtime callbacks. Time reversal is refused, a same-timestamp advance
    /// is a no-op, and long pauses are just large values — monotonicity is
    /// preserved in every case.
    /// </summary>
    public sealed class ManualHandStreamClock : IHandStreamClock
    {
        private double _now;

        public double Now => _now;

        /// <summary>
        /// Advance to <paramref name="timestamp"/>. Refuses reversal with the
        /// exact current value and refuses non-finite values outright; a
        /// no-op when the value is unchanged.
        /// </summary>
        public void Advance(double timestamp)
        {
            if (double.IsNaN(timestamp) || double.IsInfinity(timestamp))
                throw new ArgumentException(
                    $"non-finite timestamp refused: {timestamp}");
            if (timestamp < _now)
                throw new ArgumentException(
                    $"clock reversal refused: {timestamp} < {_now}");
            _now = timestamp;
        }

        /// <summary>Advance by a non-negative finite delta.</summary>
        public void AdvanceBy(double delta)
        {
            if (double.IsNaN(delta) || double.IsInfinity(delta))
                throw new ArgumentException(
                    $"non-finite delta refused: {delta}");
            if (delta < 0.0)
                throw new ArgumentException(
                    $"negative advance refused: {delta}");
            _now += delta;
        }
    }

    /// <summary>
    /// Wall-clock-backed monotonic clock using <see cref="System.Diagnostics.Stopwatch"/>
    /// semantics via the highest-resolution monotonic source available; reads
    /// never go backwards.
    /// </summary>
    public sealed class SystemHandStreamClock : IHandStreamClock
    {
        private readonly long _startTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        private readonly double _secondsPerTick = 1.0 / System.Diagnostics.Stopwatch.Frequency;
        private double _last;

        public double Now
        {
            get
            {
                double value = (System.Diagnostics.Stopwatch.GetTimestamp() - _startTicks) * _secondsPerTick;
                if (value < _last) value = _last; // monotonic guard against timer granularity
                _last = value;
                return value;
            }
        }
    }

    /// <summary>
    /// Segment states for <see cref="SegmentController"/>. A segment groups a
    /// contiguous run of one source identity; leaving or resetting a segment
    /// must drop all segment-scoped state (no cross-segment state survives).
    /// </summary>
    public enum SegmentState
    {
        /// <summary>No segment open yet (initial state and after Close).</summary>
        Idle,
        /// <summary>Segment open and consuming samples.</summary>
        Open,
        /// <summary>Segment open but a timeout window expired without the
        /// expected callback; recovery requires an explicit reset.</summary>
        TimedOut,
        /// <summary>Segment was explicitly reset by the consumer.</summary>
        Reset,
    }

    /// <summary>
    /// Deterministic segment controller over an injected clock. Opens a
    /// segment, schedules timeout checks that are evaluated only when the
    /// consumer polls (no runtime callbacks), and resets segment state
    /// without touching the frozen H18 payload.
    /// </summary>
    public sealed class SegmentController
    {
        private readonly IHandStreamClock _clock;
        private readonly double _timeoutSeconds;
        private SegmentState _state = SegmentState.Idle;
        private string _segmentId;
        private string _sourceId;
        private double _segmentStart;
        private double _lastActivity;
        private long _segmentsOpened;
        private readonly List<string> _terminalLog = new List<string>();

        public SegmentController(IHandStreamClock clock, double timeoutSeconds)
        {
            if (clock == null) throw new ArgumentNullException(nameof(clock));
            if (!(timeoutSeconds > 0.0) || double.IsNaN(timeoutSeconds) || double.IsInfinity(timeoutSeconds))
                throw new ArgumentException("timeoutSeconds must be a finite positive number");
            _clock = clock;
            _timeoutSeconds = timeoutSeconds;
        }

        public SegmentState State => _state;
        public string SegmentId => _segmentId;
        public string SourceId => _sourceId;
        public double SegmentStart => _segmentStart;
        public double LastActivity => _lastActivity;
        public long SegmentsOpened => _segmentsOpened;
        public IReadOnlyList<string> TerminalLog => _terminalLog;

        /// <summary>
        /// Open a new segment for <paramref name="segmentId"/> from
        /// <paramref name="sourceId"/>. Refused unless the controller is
        /// Idle: Open, TimedOut and Reset states all require an explicit
        /// <see cref="ResetSegment"/> first, so recovery is always deliberate.
        /// Empty/null ids are refused: a segment without a traceable identity
        /// would defeat the terminal log.
        /// </summary>
        public bool TryOpen(string segmentId, string sourceId)
        {
            if (_state != SegmentState.Idle)
                return false;
            if (string.IsNullOrEmpty(segmentId) || string.IsNullOrEmpty(sourceId))
                return false;
            _segmentId = segmentId;
            _sourceId = sourceId;
            _segmentStart = _clock.Now;
            _lastActivity = _clock.Now;
            _state = SegmentState.Open;
            _segmentsOpened++;
            return true;
        }

        /// <summary>
        /// Record activity inside the open segment. Same-timestamp repeats
        /// are idempotent; a refused (reversed) clock value cannot occur
        /// because the clock itself refuses reversal.
        /// </summary>
        public bool Touch()
        {
            if (_state != SegmentState.Open)
                return false;
            _lastActivity = _clock.Now;
            return true;
        }

        /// <summary>
        /// Poll the timeout window: when the injected clock has moved beyond
        /// the timeout with no Touch since LastActivity, the segment enters
        /// <see cref="SegmentState.TimedOut"/> (the no-callback case).
        /// </summary>
        public SegmentState CheckTimeout()
        {
            if (_state != SegmentState.Open)
                return _state;
            if (_clock.Now - _lastActivity > _timeoutSeconds)
            {
                _state = SegmentState.TimedOut;
                _terminalLog.Add($"{_segmentId}:timeout@{_clock.Now:0.000}");
            }
            return _state;
        }

        /// <summary>
        /// Close the open segment normally. All segment-scoped timing is
        /// dropped with the ids: after a close, no previous segment timing
        /// remains visible. (Credible terminal evidence is the caller's
        /// responsibility; this only records the terminal.)
        /// </summary>
        public bool TryClose()
        {
            if (_state != SegmentState.Open)
                return false;
            _terminalLog.Add($"{_segmentId}:closed@{_clock.Now:0.000}");
            _state = SegmentState.Idle;
            _segmentId = null;
            _sourceId = null;
            _segmentStart = 0.0;
            _lastActivity = 0.0;
            return true;
        }

        /// <summary>
        /// Reset from any state to Idle. All segment-scoped state is dropped:
        /// no ids, no timestamps, no pending timeout window survives. Exactly
        /// one terminal record per episode: a TimedOut segment already has its
        /// terminal from the timeout poll, so the reset records nothing extra.
        /// </summary>
        public void ResetSegment()
        {
            bool terminalAlreadyRecorded = _state == SegmentState.TimedOut;
            if (_state != SegmentState.Idle && !terminalAlreadyRecorded)
                _terminalLog.Add($"{_segmentId}:reset@{_clock.Now:0.000}");
            _state = SegmentState.Reset;
            _segmentId = null;
            _sourceId = null;
            _segmentStart = 0.0;
            _lastActivity = 0.0;
            _state = SegmentState.Idle; // Reset is transient bookkeeping; Idle is the resting state
        }
    }
}
