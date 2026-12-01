using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Feedback
{
    /// <summary>
    /// GLM-H16-021: modality of a feedback command. Device-neutral: the seam
    /// never names hardware; sinks decide what a modality means for them.
    /// </summary>
    public enum FeedbackModality
    {
        Visual,
        Haptic,
        Proprioceptive,
        Fes,
    }

    /// <summary>
    /// Refusal codes for invalid feedback commands. Every refusal is typed so
    /// producers can be told exactly why a command was not dispatched.
    /// </summary>
    public enum FeedbackRefusal
    {
        None,
        UnknownModality,
        DoseOutOfRange,
        UnknownBodyTarget,
        ClockMismatch,
        Expired,
        Duplicate,
        NoSinkForModality,
        /// <summary>CommandId null, empty, whitespace-only or over 128 chars.</summary>
        InvalidCommandId,
        /// <summary>Provenance null, empty or whitespace-only: unverifiable origin.</summary>
        InvalidProvenance,
        /// <summary>BodyTarget=declared-frame without a declared frame.</summary>
        MissingDeclaredFrame,
        /// <summary>SI dose without a declared unit contract.</summary>
        DoseUnitMissing,
        /// <summary>SI dose declares a unit the modality does not allow.</summary>
        DoseUnitNotAllowed,
        /// <summary>DoseNormalized=true combined with a physical DoseUnit: ambiguous contract.</summary>
        DoseAmbiguous,
        /// <summary>FES with physical stimulation parameters: fail-closed until an authorized device contract exists.</summary>
        FesFailClosed,
    }

    /// <summary>
    /// Closed SI-dose unit/range contract (GLM-H16-021 rework 3): each
    /// modality allows specific SI units with explicit magnitude bounds.
    /// Anything outside the allowed set or range is refused — a unit string
    /// being non-blank is no longer sufficient, and no unbounded finite
    /// magnitude (up to double.MaxValue) can slip through.
    ///
    ///  - Visual, Haptic: "s" (seconds of stimulus duration), (0, 60]
    ///  - Proprioceptive:  "s" (seconds of position/movement cue), (0, 300]
    ///  - Fes:             "s" (seconds of stimulation), (0, 60]
    ///                     "mA" (milliampere current amplitude), (0, 20]
    /// </summary>
    public static class DoseContract
    {
        public sealed class UnitRule
        {
            public string Unit;
            public double MinInclusive;
            public double MaxInclusive;
        }

        /// <summary>Allowed units and magnitude bounds per modality.</summary>
        public static UnitRule[] AllowedUnits(FeedbackModality modality)
        {
            switch (modality)
            {
                case FeedbackModality.Visual:
                case FeedbackModality.Haptic:
                    return new[]
                    {
                        new UnitRule { Unit = "s", MinInclusive = double.Epsilon, MaxInclusive = 60.0 },
                    };
                case FeedbackModality.Fes:
                    return new[]
                    {
                        new UnitRule { Unit = "s", MinInclusive = double.Epsilon, MaxInclusive = 60.0 },
                        new UnitRule { Unit = "mA", MinInclusive = double.Epsilon, MaxInclusive = 20.0 },
                    };
                case FeedbackModality.Proprioceptive:
                    return new[]
                    {
                        new UnitRule { Unit = "s", MinInclusive = double.Epsilon, MaxInclusive = 300.0 },
                    };
                default:
                    return Array.Empty<UnitRule>();
            }
        }

        /// <summary>
        /// FES "mA" is current amplitude; the other modalities carry durations
        /// only, so "mA" is refused there by rule lookup.
        /// </summary>
        public static UnitRule Find(UnitRule[] rules, string unit)
        {
            foreach (var r in rules)
                if (string.Equals(r.Unit, unit, StringComparison.Ordinal))
                    return r;
            return null;
        }
    }

    /// <summary>
    /// One typed feedback command: modality, body target, dose, clock and
    /// provenance are independent fields. Provenance is a string carried
    /// verbatim from the producer (measurement/prediction/assistance/final
    /// stay separate upstream) — the seam never rewrites it.
    /// Dose is normalized [0,1] when the modality declares a normalized dose,
    /// otherwise SI seconds (durations) — the unit is declared per command.
    /// </summary>
    public sealed class FeedbackCommand
    {
        public string CommandId { get; }
        public FeedbackModality Modality { get; }
        public string BodyTarget { get; }
        public double Dose { get; }
        public bool DoseNormalized { get; }
        public string ClockDomain { get; }
        public double Timestamp { get; }
        public double TimeToLiveSeconds { get; }
        public string Provenance { get; }
        public string DeclaredFrame { get; }
        /// <summary>SI unit declaration for non-normalized doses (e.g. "s", "N"). Required when DoseNormalized=false.</summary>
        public string DoseUnit { get; }

        public FeedbackCommand(
            string commandId,
            FeedbackModality modality,
            string bodyTarget,
            double dose,
            bool doseNormalized,
            string clockDomain,
            double timestamp,
            double timeToLiveSeconds,
            string provenance,
            string declaredFrame,
            string doseUnit = null)
        {
            CommandId = commandId;
            Modality = modality;
            BodyTarget = bodyTarget;
            Dose = dose;
            DoseNormalized = doseNormalized;
            ClockDomain = clockDomain;
            Timestamp = timestamp;
            TimeToLiveSeconds = timeToLiveSeconds;
            Provenance = provenance;
            DeclaredFrame = declaredFrame;
            DoseUnit = doseUnit;
        }

        /// <summary>
        /// Known body targets: the 26-joint hand chain ("joint-1".."joint-26"),
        /// the two hands, or the declared local frame. Anything else is refused
        /// as UnknownBodyTarget.
        /// </summary>
        public static bool IsKnownBodyTarget(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            if (target == "left-hand" || target == "right-hand" || target == "declared-frame")
                return true;
            for (int id = 1; id <= 26; id++)
                if (target == "joint-" + id) return true;
            return false;
        }
    }

    /// <summary>A software sink that can receive validated commands.</summary>
    public interface IFeedbackSink
    {
        string SinkId { get; }
        bool Accepts(FeedbackModality modality);
        void Submit(FeedbackCommand command);
    }

    /// <summary>
    /// Null sink: swallows everything. Comparator for proving the dispatcher
    /// adds no side effects of its own.
    /// </summary>
    public sealed class NullFeedbackSink : IFeedbackSink
    {
        public string SinkId => "null";
        public bool Accepts(FeedbackModality modality) => true;
        public void Submit(FeedbackCommand command) { }
    }

    /// <summary>
    /// Recording sink: retains every accepted command verbatim so tests can
    /// assert identity preservation (replay equals original).
    /// </summary>
    public sealed class RecordingFeedbackSink : IFeedbackSink
    {
        private readonly FeedbackModality? _only;

        public RecordingFeedbackSink(FeedbackModality? only = null) { _only = only; }
        public string SinkId => _only == null ? "recording-all" : "recording-" + _only.Value;
        public bool Accepts(FeedbackModality modality) => _only == null || modality == _only.Value;
        public List<FeedbackCommand> Received { get; } = new List<FeedbackCommand>();

        public void Submit(FeedbackCommand command) => Received.Add(command);
    }

    /// <summary>
    /// Replay sink: replays a recorded command stream with identity
    /// preservation (same ids, same order, same payloads).
    /// </summary>
    public sealed class ReplayFeedbackSink : IFeedbackSink
    {
        private readonly List<FeedbackCommand> _stream;
        private readonly List<FeedbackCommand> _replayed = new List<FeedbackCommand>();

        public ReplayFeedbackSink(List<FeedbackCommand> stream) { _stream = stream; }
        public string SinkId => "replay";
        public bool Accepts(FeedbackModality modality) => true;
        public void Submit(FeedbackCommand command) => _replayed.Add(command);
        public IReadOnlyList<FeedbackCommand> Replayed => _replayed;

        /// <summary>
        /// Replay the recorded stream into a validated dispatcher. Commands
        /// re-enter through the dispatcher's full validation (clock, TTL,
        /// duplicate, sink acceptance) — replay never bypasses the gates.
        /// Commands the dispatcher refuses are skipped and counted.
        /// </summary>
        public (int replayed, int refused) ReplayInto(FeedbackDispatcher dispatcher)
        {
            if (dispatcher == null) throw new ArgumentNullException(nameof(dispatcher));
            int replayed = 0, refused = 0;
            foreach (var command in _stream)
            {
                var result = dispatcher.Submit(command);
                if (result.Accepted) replayed++;
                else refused++;
            }
            return (replayed, refused);
        }
    }

    /// <summary>
    /// Validation and dispatch. Every command is validated against the typed
    /// rules before reaching any sink; invalid commands are deterministically
    /// refused with a typed reason and never reach a sink (no real-device side
    /// effect is possible from this seam).
    /// </summary>
    public sealed class FeedbackDispatcher
    {
        private readonly List<IFeedbackSink> _sinks = new List<IFeedbackSink>();
        private readonly IHandClock _clock;
        private readonly HashSet<string> _seenIds = new HashSet<string>();

        public FeedbackDispatcher(IHandClock clock)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        public void RegisterSink(IFeedbackSink sink)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            _sinks.Add(sink);
        }

        /// <summary>Result of a Submit attempt: typed refusal or accepted count.</summary>
        public sealed class Result
        {
            public bool Accepted { get; }
            public FeedbackRefusal Refusal { get; }
            public int SinksNotified { get; }

            public Result(bool accepted, FeedbackRefusal refusal, int sinksNotified)
            {
                Accepted = accepted;
                Refusal = refusal;
                SinksNotified = sinksNotified;
            }
        }

        /// <summary>
        /// Validate then dispatch. Order of refusals is deterministic:
        /// modality, dose, target, provenance/frame, clock, expiry,
        /// duplicate, sink availability. The duplicate check consumes
        /// _seenIds only after at least one sink has been proven willing to
        /// accept, so a NoSinkForModality retry is not converted into a
        /// Duplicate refusal.
        /// </summary>
        public Result Submit(FeedbackCommand command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));

            if (!Enum.IsDefined(typeof(FeedbackModality), command.Modality))
                return new Result(false, FeedbackRefusal.UnknownModality, 0);

            if (double.IsNaN(command.Dose) || double.IsInfinity(command.Dose) || command.Dose < 0.0
                || (command.DoseNormalized && command.Dose > 1.0))
                return new Result(false, FeedbackRefusal.DoseOutOfRange, 0);

            // SI-dose unit contract: a non-normalized dose must declare a unit
            // the modality actually allows, with a magnitude inside that
            // unit's closed range. A non-blank unit string alone is not a
            // contract — "furlongs" or double.MaxValue must both be refused.
            if (command.DoseNormalized)
            {
                // A normalized command must NOT carry a physical unit: the two
                // declarations together are ambiguous (which one governs the
                // sink?) and a conflicting pair could smuggle physical meaning
                // past the unit/range gate.
                if (!string.IsNullOrWhiteSpace(command.DoseUnit))
                    return new Result(false, FeedbackRefusal.DoseAmbiguous, 0);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(command.DoseUnit))
                    return new Result(false, FeedbackRefusal.DoseUnitMissing, 0);

                // FES fails closed for physical stimulation parameters: until an
                // authorized device-specific contract exists, no physical-valued
                // FES command may reach any sink. Only normalized FES commands
                // (pure software seams) pass.
                if (command.Modality == FeedbackModality.Fes)
                    return new Result(false, FeedbackRefusal.FesFailClosed, 0);

                var rule = DoseContract.Find(DoseContract.AllowedUnits(command.Modality), command.DoseUnit);
                if (rule == null)
                    return new Result(false, FeedbackRefusal.DoseUnitNotAllowed, 0);
                if (command.Dose < rule.MinInclusive || command.Dose > rule.MaxInclusive)
                    return new Result(false, FeedbackRefusal.DoseOutOfRange, 0);
            }

            if (!FeedbackCommand.IsKnownBodyTarget(command.BodyTarget))
                return new Result(false, FeedbackRefusal.UnknownBodyTarget, 0);

            // Command identity must be a traceable non-empty bounded string
            // with no whitespace-only forms; a null/empty/whitespace id would
            // be invisible to the duplicate check.
            if (string.IsNullOrWhiteSpace(command.CommandId) || command.CommandId.Length > 128)
                return new Result(false, FeedbackRefusal.InvalidCommandId, 0);

            // Provenance and declared frame are carried verbatim, but they
            // must be auditable: empty or whitespace-only provenance (and an
            // empty declared frame when the body target is the declared frame
            // itself) would make the command unverifiable.
            if (string.IsNullOrWhiteSpace(command.Provenance))
                return new Result(false, FeedbackRefusal.InvalidProvenance, 0);
            if (command.BodyTarget == "declared-frame" && string.IsNullOrWhiteSpace(command.DeclaredFrame))
                return new Result(false, FeedbackRefusal.MissingDeclaredFrame, 0);

            if (string.IsNullOrEmpty(command.ClockDomain) || command.ClockDomain != _clock.ClockDomain
                || double.IsNaN(command.Timestamp) || double.IsInfinity(command.Timestamp)
                || command.Timestamp > _clock.Now)
                return new Result(false, FeedbackRefusal.ClockMismatch, 0);

            // TTL must be finite: NaN/+Infinity bypass both expiry checks
            // and would make a command effectively immortal.
            if (double.IsNaN(command.TimeToLiveSeconds) || double.IsInfinity(command.TimeToLiveSeconds))
                return new Result(false, FeedbackRefusal.Expired, 0);
            if (command.TimeToLiveSeconds < 0.0
                || _clock.Now - command.Timestamp > command.TimeToLiveSeconds)
                return new Result(false, FeedbackRefusal.Expired, 0);

            // Prove at least one sink accepts this modality BEFORE consuming
            // the command id, otherwise a NoSinkForModality retry would be
            // (wrongly) converted into a Duplicate refusal.
            bool anySinkAccepts = false;
            foreach (var sink in _sinks)
            {
                if (sink.Accepts(command.Modality)) { anySinkAccepts = true; break; }
            }
            if (!anySinkAccepts)
                return new Result(false, FeedbackRefusal.NoSinkForModality, 0);

            if (!_seenIds.Add(command.CommandId))
                return new Result(false, FeedbackRefusal.Duplicate, 0);

            int notified = 0;
            foreach (var sink in _sinks)
            {
                if (!sink.Accepts(command.Modality)) continue;
                sink.Submit(command);
                notified++;
            }

            return new Result(true, FeedbackRefusal.None, notified);
        }
    }

    /// <summary>Clock abstraction for expiry checks (injected, deterministic).</summary>
    public interface IHandClock
    {
        string ClockDomain { get; }
        double Now { get; }
    }

    /// <summary>
    /// Manual clock for deterministic tests: self-contained on this task's
    /// accepted baseline (no dependency on the pending H18-024 branch).
    /// Reversal refused; same-timestamp advance idempotent.
    /// </summary>
    public sealed class ManualHandClock : IHandClock
    {
        private double _now;

        public ManualHandClock(string clockDomain)
        {
            if (string.IsNullOrEmpty(clockDomain))
                throw new ArgumentException("clockDomain is required");
            ClockDomain = clockDomain;
        }

        public string ClockDomain { get; }

        public double Now => _now;

        public void Advance(double timestamp)
        {
            if (double.IsNaN(timestamp) || double.IsInfinity(timestamp))
                throw new ArgumentException($"non-finite timestamp refused: {timestamp}");
            if (timestamp < _now)
                throw new ArgumentException($"clock reversal refused: {timestamp} < {_now}");
            _now = timestamp;
        }
    }
}
