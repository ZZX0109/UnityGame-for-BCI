using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Control;
using Neuralife.VirtualHand.Feedback;
using Neuralife.VirtualHand.H15;

namespace Neuralife.VirtualHand.Experiments.Embodied
{
    /// <summary>
    /// GLM-H16-102: labels, condition ids and validation for the embodied
    /// testbed. The runner class below drives the ACCEPTED H15 governor
    /// (glm-h15-101) and the ACCEPTED H16-101 cue delivery — no second
    /// arbiter, feedback scheduler or contact/measurement source is
    /// created here.
    ///
    /// Label discipline (frozen spec):
    ///  - SyntheticMeasured: synthetic fixture values, never a real
    ///    sensor measurement;
    ///  - InferredIntent: an inference, never relabelled as measured;
    ///  - MirroredDisplayOnly: mirrors a previous condition's output for
    ///    display — it NEVER enters the measured command path and never
    ///    grants contact permission.
    /// </summary>
    public static class GLMH16102Runtime
    {
        public const string SourceSyntheticMeasured = "SyntheticMeasured";
        public const string SourceInferredIntent = "InferredIntent";
        public const string SourceMirroredDisplayOnly = "MirroredDisplayOnly";

        /// <summary>Unique condition id, e.g. "H16-102:FullAssistance:InferredIntent".</summary>
        public static string ConditionId(AssistanceMode mode, string source)
        {
            return "H16-102:" + ModeName(mode) + ":" + SourceName(source);
        }

        public static string ModeName(AssistanceMode mode)
        {
            switch (mode)
            {
                case AssistanceMode.UserAutonomous: return "UserAutonomous";
                case AssistanceMode.OnDemandAssistance: return "OnDemandAssistance";
                case AssistanceMode.FullAssistance: return "FullAssistance";
                default: throw new ArgumentException("unknown mode");
            }
        }

        public static string SourceName(string source)
        {
            switch (source)
            {
                case SourceSyntheticMeasured:
                case SourceInferredIntent:
                case SourceMirroredDisplayOnly:
                    return source;
                default: throw new ArgumentException("unknown source condition");
            }
        }

        /// <summary>
        /// True when the source condition may drive the measured command
        /// path. MirroredDisplayOnly never may.
        /// </summary>
        public static bool CanDriveMeasuredPath(string source)
        {
            return source != SourceMirroredDisplayOnly;
        }

        /// <summary>Provenance label for a source condition.</summary>
        public static string SourceLabel(string source)
        {
            switch (source)
            {
                case SourceSyntheticMeasured:
                    return "synthetic-fixture (NOT a real sensor measurement)";
                case SourceInferredIntent:
                    return "inference (never relabelled as measured)";
                case SourceMirroredDisplayOnly:
                    return "mirror-display-only (never enters the measured "
                           + "command path; never grants contact permission)";
                default:
                    throw new ArgumentException("unknown source condition");
            }
        }

        /// <summary>
        /// Contact permission stays with the host's own FSM: the mirrored
        /// condition can never grant it.
        /// </summary>
        public static bool GrantsContactPermission(string source)
        {
            return CanDriveMeasuredPath(source);
        }

        public static IReadOnlyList<string> Sources()
        {
            return new[]
            {
                SourceSyntheticMeasured, SourceInferredIntent,
                SourceMirroredDisplayOnly,
            };
        }

        /// <summary>All nine condition ids in frozen order.</summary>
        public static IReadOnlyList<string> AllConditionIds()
        {
            var ids = new List<string>();
            foreach (AssistanceMode mode in Enum.GetValues(typeof(AssistanceMode)))
                foreach (var source in Sources())
                    ids.Add(ConditionId(mode, source));
            return ids;
        }
    }

    /// <summary>
    /// One append-only trial record: everything the frozen spec requires
    /// per condition, read from the accepted immutable ledgers.
    /// </summary>
    public sealed class EmbodiedTrialRecord
    {
        public string ConditionId;
        public string Mode;
        public string SourceCondition;
        public int TrialIndex;

        // separate ledgers (read, never relabelled)
        public float[] UserCommand;
        public float[] AssistanceCommand;
        public float Authority;
        public float[] FinalOutput;
        public string GovernorEventKind;
        public bool GovernorEventAccepted;

        // cue channel + requested/injected/observed timestamps kept apart
        public string CueChannel;
        public double CueSourceTime = -1;
        public double CueRequestedTime = -1;
        public double CueInjectedTime = -1;
        public double CueObservedTime = -1;

        public string Refusal;
        public bool Produced;
    }

    /// <summary>
    /// A deterministic runner for ONE condition: drives the accepted H15
    /// governor step-by-step and the accepted H16-101 cue delivery, and
    /// appends immutable trial records.
    /// </summary>
    public sealed class GLMH16102ConditionRunner
    {
        private readonly AssistanceMode _mode;
        private readonly string _source;
        private readonly GLMH15101Runtime _governor;
        private readonly GLMH16101Runtime _cues;
        private readonly List<EmbodiedTrialRecord> _records =
            new List<EmbodiedTrialRecord>();
        private int _trialIndex;
        private bool _stopped;

        private static float[] Copy(float[] a)
        {
            return a == null ? null : (float[])a.Clone();
        }

        /// <summary>
        /// r3 (hb-20261202-2020): the caller-facing trial record is a
        /// DEFENSIVE COPY — the ledger keeps the original so a caller
        /// mutating their returned record cannot rewrite logged history.
        /// Array fields are cloned per copy.
        /// </summary>
        private static EmbodiedTrialRecord CopyRecord(EmbodiedTrialRecord r)
        {
            return new EmbodiedTrialRecord
            {
                ConditionId = r.ConditionId,
                Mode = r.Mode,
                SourceCondition = r.SourceCondition,
                TrialIndex = r.TrialIndex,
                Produced = r.Produced,
                Refusal = r.Refusal,
                UserCommand = Copy(r.UserCommand),
                AssistanceCommand = Copy(r.AssistanceCommand),
                Authority = r.Authority,
                FinalOutput = Copy(r.FinalOutput),
                GovernorEventKind = r.GovernorEventKind,
                GovernorEventAccepted = r.GovernorEventAccepted,
                CueChannel = r.CueChannel,
            };
        }

        public GLMH16102ConditionRunner(AssistanceMode mode, string source,
            GLMH16101Runtime cues, JointCommandLimits limits)
        {
            _mode = mode;
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _cues = cues ?? throw new ArgumentNullException(nameof(cues));
            _governor = new GLMH15101Runtime(limits);
            ConditionId = GLMH16102Runtime.ConditionId(mode, _source);
        }

        public string ConditionId { get; }
        public AssistanceMode Mode { get { return _mode; } }
        public string SourceCondition { get { return _source; } }
        public GLMH15101Runtime Governor { get { return _governor; } }
        // r4 (hb-20261202-2219): the accessor hands out DEFENSIVE COPIES —
        // the ledger's records and their inner arrays can never be reached
        // by callers (r3's CopyRecord is applied on the way out too).
        public System.Collections.Generic.IReadOnlyList<EmbodiedTrialRecord> Records
        {
            get
            {
                var copies = new EmbodiedTrialRecord[_records.Count];
                for (int i = 0; i < _records.Count; i++)
                    copies[i] = CopyRecord(_records[i]);
                return copies;
            }
        }

        /// <summary>True when this condition may drive the measured path.</summary>
        public bool DrivesMeasuredPath =>
            GLMH16102Runtime.CanDriveMeasuredPath(_source);

        /// <summary>
        /// Runs one deterministic trial step. For MirroredDisplayOnly the
        /// values NEVER reach the governor as measured user input — the
        /// step is skipped and the record carries the typed refusal; only
        /// a display-only visual cue is emitted (never audio/FES/haptics).
        /// </summary>
        public EmbodiedTrialRecord StepTrial(float[] measurement, float[] intent,
            float[] assistance, float demandedAuthority, float intentConfidence,
            double timeSeconds, bool emitCue)
        {
            var record = new EmbodiedTrialRecord
            {
                ConditionId = ConditionId,
                Mode = GLMH16102Runtime.ModeName(_mode),
                SourceCondition = _source,
                TrialIndex = _trialIndex,
            };

            if (!GLMH16102Runtime.CanDriveMeasuredPath(_source))
            {
                record.Refusal = "mirror-display-only-no-measured-path";
                // r2 (hb-20261202-1814): after a RequestStop NO cue may be
                // emitted by the mirror branch — cues flow only while the
                // governor lineage is live. The refusal stays typed.
                if (emitCue && !_stopped)
                    RecordCue(record, _cues.EmitVisual(
                        UnityEngine.Vector3.zero, timeSeconds));
                else if (emitCue)
                    record.Refusal = "mirror-display-only-no-measured-path;stopped";
                _records.Add(record);
                _trialIndex++;
                return CopyRecord(record);
            }

            var result = _governor.Step(measurement, intent, assistance,
                demandedAuthority, intentConfidence, 0.02f, timeSeconds);
            record.Produced = result.Produced;
            record.Refusal = result.Refusal;
            if (result.Decision != null)
            {
                // r2 (hb-20261202-1814): the record owns DEFENSIVE COPIES —
                // a caller mutating the governor's PostCommand array can no
                // longer rewrite history. AssistanceCommand (the governor's
                // actual assistance contribution) and FinalOutput stay
                // distinct: FinalOutput is the composed post-authority
                // output, not an alias of the assistance array.
                record.UserCommand = Copy(result.Decision.PreCommand);
                // r3 (hb-20261202-2020): the assistance contribution is the
                // decision's OWN AssistanceCommand — NOT a second copy of
                // PostCommand. FinalOutput stays the composed post-authority
                // output. Each field is its own defensive copy.
                record.AssistanceCommand = Copy(result.Decision.LedgerEntry.AssistanceCommand);
                record.FinalOutput = Copy(result.Decision.PostCommand);
                record.Authority = result.Decision.AuthorityApplied;
            }
            if (emitCue && result.Produced && !_stopped)
                RecordCue(record, _cues.EmitVisual(
                    UnityEngine.Vector3.zero, timeSeconds));
            _records.Add(record);
            _trialIndex++;
            return CopyRecord(record);
        }

        private static void RecordCue(EmbodiedTrialRecord record, FeedbackCue cue)
        {
            record.CueChannel = cue.Channel.ToString();
            // FeedbackCue carries the SCHEDULED time (source + latency +
            // jitter); the requested/injected/observed triple is read from
            // the sink's immutable delivery ledger via DrainCueDeliveries.
            record.CueSourceTime = cue.ScheduledTime;
            record.CueRequestedTime = cue.ScheduledTime;
        }

        /// <summary>Explicit, separately recorded resume after a latch.</summary>
        public ModeChangeResult Resume(double timeSeconds)
        {
            return _governor.Resume(timeSeconds, out _);
        }

        public ModeChangeResult RequestStop(double timeSeconds)
        {
            _stopped = true; // no cue may bypass the stopped governor
            return _governor.RequestStop(timeSeconds, out _);
        }

        public ModeChangeResult Veto(long ledgerIndex, double timeSeconds)
        {
            return _governor.Veto(ledgerIndex, timeSeconds, out _);
        }

        /// <summary>Snapshot of the governor's immutable event ledger.</summary>
        public IReadOnlyList<GovernorEvent> GovernorEvents => _governor.Events;

        /// <summary>
        /// Captures the cue sink's delivery ledger AFTER a DrainDue pass:
        /// requested/injected/observed timestamps stay separate per
        /// delivery (jitter never merges them).
        /// </summary>
        public IReadOnlyList<RecordedDelivery> DrainCueDeliveries(double now)
        {
            _cues.Sink.DeliverDue(now);
            return _cues.Sink.Delivered;
        }
    }
}
