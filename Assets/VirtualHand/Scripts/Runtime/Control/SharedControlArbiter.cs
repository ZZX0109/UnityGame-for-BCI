using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace Neuralife.VirtualHand.Control
{
    /// <summary>
    /// GLM-H15-020: one typed arbitration decision. The four provenance
    /// channels (measurement, intent inference, assistance, final output)
    /// stay separate end to end: the decision carries the selected user
    /// contribution, the assistance contribution, the authority actually
    /// applied and the pre/post safety commands — none of them is ever
    /// relabelled as another class.
    /// </summary>
    public sealed class SharedControlDecision
    {
        /// <summary>Arbitrated command BEFORE the safety projection (normalized 0..1 contract).</summary>
        public float[] PreCommand { get; }
        /// <summary>Command AFTER the accepted JointCommandComposer safety projection.</summary>
        public float[] PostCommand { get; }
        /// <summary>Per-channel provenance of the USER contribution (measurement or inference).</summary>
        public string[] UserProvenance { get; }
        /// <summary>Authority applied after clamping to [0,1] (reproducible).</summary>
        public float AuthorityApplied { get; }
        /// <summary>Intent confidence actually used for the selection gate.</summary>
        public float IntentConfidence { get; }
        /// <summary>True when the channel was safety-clipped (pre != post).</summary>
        public bool[] Clipped { get; }
        /// <summary>True when the arbitration produced a drivable command.</summary>
        public bool Valid { get; }
        /// <summary>Typed refusal code, or null when valid.</summary>
        public string Refusal { get; }
        /// <summary>The ledger entry recording this decision (inputs, authority, counterfactual).</summary>
        public AuthorityLedgerEntry LedgerEntry { get; }

        public SharedControlDecision(float[] preCommand, float[] postCommand, string[] userProvenance,
            float authorityApplied, float intentConfidence, bool[] clipped, bool valid, string refusal,
            AuthorityLedgerEntry ledgerEntry)
        {
            PreCommand = preCommand;
            PostCommand = postCommand;
            UserProvenance = userProvenance;
            AuthorityApplied = authorityApplied;
            IntentConfidence = intentConfidence;
            Clipped = clipped;
            Valid = valid;
            Refusal = refusal;
            LedgerEntry = ledgerEntry;
        }
    }

    /// <summary>Typed refusal codes for the shared-control arbiter.</summary>
    public static class SharedControlRefusal
    {
        public const string NonFiniteCommand = "NON_FINITE_COMMAND";
        public const string NonFiniteAuthority = "NON_FINITE_AUTHORITY";
        public const string NonFiniteConfidence = "NON_FINITE_CONFIDENCE";
        public const string NonFiniteTime = "NON_FINITE_TIME";
        public const string ConfidenceOutOfRange = "CONFIDENCE_OUT_OF_RANGE";
        public const string AuthorityOutOfRange = "AUTHORITY_OUT_OF_RANGE";
        public const string MissingMeasurement = "MISSING_MEASUREMENT";
        public const string ChannelCount = "CHANNEL_COUNT";
        public const string BadDt = "BAD_DT";

        public static string Describe(string code)
        {
            switch (code)
            {
                case NonFiniteCommand: return "a command sample is non-finite and cannot be driven";
                case NonFiniteAuthority: return "authority is non-finite";
                case NonFiniteConfidence: return "intent confidence is non-finite";
                case NonFiniteTime: return "the arbitration time must be a finite number of seconds";
                case ConfidenceOutOfRange: return "intent confidence must be inside 0..1";
                case AuthorityOutOfRange: return "declared authority must be inside 0..1";
                case MissingMeasurement: return "measurement channel is missing and intent confidence is below the gate — no trustworthy user contribution";
                case ChannelCount: return "a provided channel must hold exactly 20 entries (or be absent)";
                case BadDt: return "dt must be finite and positive (seconds)";
                default: return "unspecified refusal";
            }
        }
    }

    /// <summary>
    /// One immutable ledger line: the audited inputs (selected user
    /// contribution, assistance), the applied authority, the pre/post safety
    /// commands, the clipping witness and the counterfactual. Array getters
    /// hand out copies, so caller-side mutation can never rewrite recorded
    /// authority or evidence.
    /// </summary>
    public sealed class AuthorityLedgerEntry
    {
        private readonly float[] _preCommand;
        private readonly float[] _postCommand;
        private readonly bool[] _clipped;
        private readonly float[] _counterfactualNoAssistance;
        private readonly float[] _userCommand;
        private readonly float[] _assistanceCommand;

        public AuthorityLedgerEntry(long index, double timeSeconds, float authorityApplied, float intentConfidence,
            float[] preCommand, float[] postCommand, bool[] clipped,
            float[] counterfactualNoAssistance, bool counterfactualKnown, string refusal,
            string userProvenance, float[] userCommand, float[] assistanceCommand)
        {
            Index = index;
            TimeSeconds = timeSeconds;
            AuthorityApplied = authorityApplied;
            IntentConfidence = intentConfidence;
            _preCommand = preCommand;
            _postCommand = postCommand;
            _clipped = clipped;
            _counterfactualNoAssistance = counterfactualNoAssistance;
            CounterfactualKnown = counterfactualKnown;
            Refusal = refusal;
            UserProvenance = userProvenance;
            _userCommand = userCommand;
            _assistanceCommand = assistanceCommand;
        }

        public long Index { get; }
        public double TimeSeconds { get; }
        public float AuthorityApplied { get; }
        public float IntentConfidence { get; }
        /// <summary>Provenance of the selected user contribution (measurement/inference); null on refusals.</summary>
        public string UserProvenance { get; }

        public float[] PreCommand { get { return _preCommand == null ? null : (float[])_preCommand.Clone(); } }
        public float[] PostCommand { get { return _postCommand == null ? null : (float[])_postCommand.Clone(); } }
        public bool[] Clipped { get { return _clipped == null ? null : (bool[])_clipped.Clone(); } }
        /// <summary>Recorded user-only counterfactual; null means UNKNOWN (never silently omitted).</summary>
        public float[] CounterfactualNoAssistance
        {
            get { return _counterfactualNoAssistance == null ? null : (float[])_counterfactualNoAssistance.Clone(); }
        }
        /// <summary>The selected user contribution as arbitrated (auditable input).</summary>
        public float[] UserCommand { get { return _userCommand == null ? null : (float[])_userCommand.Clone(); } }
        /// <summary>The assistance contribution as arbitrated (auditable input; null when absent).</summary>
        public float[] AssistanceCommand { get { return _assistanceCommand == null ? null : (float[])_assistanceCommand.Clone(); } }
        public bool CounterfactualKnown { get; }
        public string Refusal { get; }
    }

    /// <summary>
    /// Append-only authority ledger: every arbitration (valid or refused) is
    /// recorded with its audited inputs, applied authority, clipping witness
    /// and the explicit counterfactual — or an explicit UNKNOWN marker. The
    /// public view is a true read-only wrapper (no cast back to a mutable
    /// list), and the only write paths are internal to the ledger.
    /// </summary>
    public sealed class AuthorityLedger
    {
        private readonly List<AuthorityLedgerEntry> _entries = new List<AuthorityLedgerEntry>();
        private readonly ReadOnlyCollection<AuthorityLedgerEntry> _view;

        public AuthorityLedger()
        {
            _view = new ReadOnlyCollection<AuthorityLedgerEntry>(_entries);
        }

        /// <summary>True read-only view: cast-back mutation is impossible.</summary>
        public ReadOnlyCollection<AuthorityLedgerEntry> Entries => _view;

        public AuthorityLedgerEntry Append(AuthorityLedgerEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            _entries.Add(entry);
            return entry;
        }

        /// <summary>
        /// Fills the counterfactual of the newest entry exactly once: an
        /// UNKNOWN entry may become known, but an already-recorded
        /// counterfactual is immutable evidence and is never rewritten.
        /// </summary>
        internal void SetCounterfactual(AuthorityLedgerEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            if (_entries.Count == 0) throw new InvalidOperationException("ledger is empty");
            var last = _entries[_entries.Count - 1];
            if (last.Index != entry.Index)
                throw new InvalidOperationException("counterfactual must target the newest entry");
            if (last.CounterfactualKnown)
                throw new InvalidOperationException("recorded counterfactual evidence is immutable");
            _entries[_entries.Count - 1] = entry;
        }

        /// <summary>Entries count (explicit denominator for the review receipt).</summary>
        public int Count => _entries.Count;
    }

    /// <summary>
    /// GLM-H15-020 shared-control arbitration: blends or selects ONLY the
    /// declared channels (measurement / intent inference / assistance), then
    /// projects the blend through the accepted JointCommandComposer safety
    /// projection, retaining the audited inputs, the pre and post commands
    /// and the applied authority in an append-only ledger.
    ///
    /// Selection gate: with intent confidence at or above
    /// <see cref="ConfidenceGate"/> the user contribution is the intent
    /// (inference) channel; below the gate it falls back to the measurement
    /// channel — low confidence can never silently promote inferred intent.
    ///
    /// Blend semantics are frozen ADDITIVE, numerically matching the existing
    /// R13 contract (HandSynergyDecoder.Arbitrate): with the zero-assistance
    /// shortcut, pre = user + authority·assist computed in double and cast
    /// once — a parity test pins the arbiter to the R13 output bit-for-bit.
    ///
    /// The real command and the no-assistance counterfactual are projected by
    /// TWO SEPARATE composer instances over the same accepted limits. The
    /// counterfactual projector advances on EVERY valid step, so the
    /// unassisted history is continuous and reproducible even for steps where
    /// no assistance was declared (there the unassisted history IS the real
    /// history). Refused steps record an explicit UNKNOWN counterfactual —
    /// never a silent omission.
    ///
    /// Production writing remains owned by the existing HandInputRouter;
    /// this class is a pure state machine with no scene or driver coupling.
    /// </summary>
    public sealed class SharedControlArbiter
    {
        public const int ChannelCount = JointCommandLayer.ChannelCount;
        /// <summary>Intent confidence at or above this gate selects the inference channel.</summary>
        public const float ConfidenceGate = 0.5f;

        private readonly JointCommandComposer _realProjector;
        private readonly JointCommandComposer _unassistedProjector;
        private readonly AuthorityLedger _ledger = new AuthorityLedger();
        private long _index;

        public SharedControlArbiter(JointCommandLimits limits)
        {
            if (limits == null) throw new ArgumentNullException(nameof(limits));
            _realProjector = new JointCommandComposer(limits);
            _unassistedProjector = new JointCommandComposer(limits);
        }

        /// <summary>The append-only ledger of every arbitration (valid or refused).</summary>
        public AuthorityLedger Ledger => _ledger;

        /// <summary>
        /// Arbitrates one control step. measurement / intent / assistance are
        /// 20-channel commands on the normalized 0..1 contract (absent
        /// channels are null); authority01 is the declared assistance
        /// authority (0..1); intentConfidence the declared confidence of the
        /// intent channel (0..1); dt the safety projection step and
        /// timeSeconds the finite ledger timestamp (seconds). Refusals are
        /// fail-closed: no command is produced, the refusal is ledgered with
        /// an UNKNOWN counterfactual.
        /// </summary>
        public SharedControlDecision Arbitrate(float[] measurement, float[] intent, float[] assistance,
            float authority01, float intentConfidence, float dt, double timeSeconds)
        {
            string refusal = Validate(measurement, intent, assistance, authority01, intentConfidence, dt, timeSeconds);
            if (refusal != null)
            {
                var entry = _ledger.Append(new AuthorityLedgerEntry(
                    _index++, timeSeconds, SafeAuthority(authority01), SafeConfidence(intentConfidence),
                    null, null, null, null, false, refusal, null, null, null));
                return new SharedControlDecision(null, null, null, entry.AuthorityApplied,
                    SafeConfidence(intentConfidence), null, false, refusal, entry);
            }

            // --- channel selection: low confidence can never promote intent ---
            var userProvenance = new string[ChannelCount];
            var user = new float[ChannelCount];
            bool useIntent = intentConfidence >= ConfidenceGate && intent != null;
            for (int c = 0; c < ChannelCount; c++)
            {
                if (useIntent)
                {
                    user[c] = intent[c];
                    userProvenance[c] = JointCommandProvenance.Inference;
                }
                else
                {
                    user[c] = measurement[c];
                    userProvenance[c] = JointCommandProvenance.Measurement;
                }
            }

            // --- frozen ADDITIVE blend, numerically matched to R13 ---
            float authority = ClampAuthority(authority01);
            var pre = new float[ChannelCount];
            for (int c = 0; c < ChannelCount; c++)
            {
                float assist = assistance != null ? assistance[c] : 0f;
                // Same zero-shortcut and double arithmetic as
                // HandSynergyDecoder.Arbitrate for bit-for-bit parity; the
                // result is clamped per channel exactly like R13's
                // ProjectChannel onto the frozen 0..1 contract.
                double value = authority == 0f || assist == 0f
                    ? (double)user[c]
                    : (double)user[c] + (double)authority * (double)assist;
                pre[c] = Mathf.Clamp((float)value, 0f, 1f);
            }

            // --- reuse the accepted safety projection (ROM + temporal bounds) ---
            float[] post = ProjectSafety(pre, dt);

            // --- independent clipping witnesses (decision and ledger never share storage) ---
            var clippedForDecision = new bool[ChannelCount];
            var clippedForLedger = new bool[ChannelCount];
            for (int c = 0; c < ChannelCount; c++)
            {
                clippedForDecision[c] = Mathf.Abs(pre[c] - post[c]) > 1e-6f;
                clippedForLedger[c] = clippedForDecision[c];
            }

            // --- the unassisted history advances on EVERY valid step ---
            float[] unassisted = ProjectWith(_unassistedProjector, user, dt);

            var ledgerEntry = _ledger.Append(new AuthorityLedgerEntry(
                _index++, timeSeconds, authority, intentConfidence,
                Copy(pre), Copy(post), clippedForLedger, unassisted,
                true, null, userProvenance[0], Copy(user),
                assistance != null ? Copy(assistance) : null));

            return new SharedControlDecision(pre, Copy(post), userProvenance, authority, intentConfidence,
                clippedForDecision, true, null, ledgerEntry);
        }

        /// <summary>
        /// Projects the arbitrated command through the accepted
        /// JointCommandComposer safety projection (ROM clamp + velocity and
        /// acceleration bounds) for the step dt in seconds. Public per the
        /// frozen spec; the projection state is this arbiter's own real
        /// composer, so identical (command, dt) sequences reproduce identical
        /// post commands.
        /// </summary>
        public float[] ProjectSafety(float[] preCommand, float dt)
        {
            return ProjectWith(_realProjector, preCommand, dt);
        }

        /// <summary>
        /// Records the no-assistance counterfactual on the newest entry.
        /// The command is validated (exact channel count, finite values) and
        /// copied; recorded evidence is immutable — an entry whose
        /// counterfactual is already known can never be rewritten.
        /// </summary>
        public void RecordCounterfactual(float[] noAssistanceCommand, bool known)
        {
            if (_ledger.Count == 0) throw new InvalidOperationException("ledger is empty");
            var last = _ledger.Entries[_ledger.Count - 1];
            if (last.CounterfactualKnown)
                throw new InvalidOperationException("recorded counterfactual evidence is immutable");
            if (!known)
            {
                if (noAssistanceCommand != null)
                    throw new ArgumentException("an UNKNOWN counterfactual must not carry a command");
                return; // stays UNKNOWN: the explicit marker is already recorded
            }
            if (noAssistanceCommand == null || noAssistanceCommand.Length != ChannelCount)
                throw new ArgumentException($"a known counterfactual must hold {ChannelCount} channels");
            for (int i = 0; i < noAssistanceCommand.Length; i++)
            {
                if (float.IsNaN(noAssistanceCommand[i]) || float.IsInfinity(noAssistanceCommand[i]))
                    throw new ArgumentException("counterfactual contains a non-finite value at " + i);
            }
            _ledger.SetCounterfactual(new AuthorityLedgerEntry(
                last.Index, last.TimeSeconds, last.AuthorityApplied, last.IntentConfidence,
                last.PreCommand, last.PostCommand, last.Clipped,
                noAssistanceCommand, true, last.Refusal,
                last.UserProvenance, last.UserCommand, last.AssistanceCommand));
        }

        private static float[] ProjectWith(JointCommandComposer projector, float[] command, float dt)
        {
            if (command == null || command.Length != ChannelCount)
                throw new ArgumentException($"command must hold {ChannelCount} channels", nameof(command));
            return projector.ProjectLimits(Copy(command), dt);
        }

        private string Validate(float[] measurement, float[] intent, float[] assistance,
            float authority01, float intentConfidence, float dt, double timeSeconds)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f)
                return SharedControlRefusal.BadDt;
            if (double.IsNaN(timeSeconds) || double.IsInfinity(timeSeconds))
                return SharedControlRefusal.NonFiniteTime;
            if (float.IsNaN(authority01) || float.IsInfinity(authority01))
                return SharedControlRefusal.NonFiniteAuthority;
            if (authority01 < 0f || authority01 > 1f)
                return SharedControlRefusal.AuthorityOutOfRange;
            if (float.IsNaN(intentConfidence) || float.IsInfinity(intentConfidence))
                return SharedControlRefusal.NonFiniteConfidence;
            if (intentConfidence < 0f || intentConfidence > 1f)
                return SharedControlRefusal.ConfidenceOutOfRange;
            if (measurement == null && (intent == null || intentConfidence < ConfidenceGate))
                return SharedControlRefusal.MissingMeasurement;
            if (!HasValidShape(measurement) || !HasValidShape(intent) || !HasValidShape(assistance))
                return SharedControlRefusal.ChannelCount;
            if (!IsFinite(measurement) || !IsFinite(intent) || !IsFinite(assistance))
                return SharedControlRefusal.NonFiniteCommand;
            return null;
        }

        private static bool HasValidShape(float[] v)
        {
            return v == null || v.Length == ChannelCount;
        }

        private static bool IsFinite(float[] v)
        {
            if (v == null) return true; // null channels are a selection question, not a finiteness fault
            for (int i = 0; i < v.Length; i++)
            {
                if (float.IsNaN(v[i]) || float.IsInfinity(v[i])) return false;
            }
            return true;
        }

        private static float ClampAuthority(float a) => Mathf.Clamp(a, 0f, 1f);

        private static float SafeAuthority(float a)
        {
            // Refusal path: the raw authority is untrustworthy; record a
            // defined value (0) instead of an engine-undefined NaN clamp.
            return float.IsNaN(a) || float.IsInfinity(a) ? 0f : ClampAuthority(a);
        }

        private static float SafeConfidence(float c)
        {
            return float.IsNaN(c) || float.IsInfinity(c) ? 0f : c;
        }

        private static float[] Copy(float[] v)
        {
            var c = new float[v.Length];
            Array.Copy(v, c, v.Length);
            return c;
        }
    }
}
