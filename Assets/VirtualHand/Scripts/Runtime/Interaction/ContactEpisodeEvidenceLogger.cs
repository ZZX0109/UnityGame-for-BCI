using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>
    /// GLM-H08-022: WHY a contact sample is (or is not) eligible to start or
    /// continue an episode. Eligibility is a SEPARATION concern: a sample the
    /// DISPLAY layer renders (e.g. a hover highlight) is not automatically a
    /// sample the EVIDENCE layer may record as a contact episode. Typed,
    /// never a string.
    /// </summary>
    public enum ContactEligibilityReason
    {
        /// <summary>The sample may start/continue an episode.</summary>
        Eligible = 0,
        /// <summary>Tracking for this finger was lost (sample invalid).</summary>
        TrackingLost = 1,
        /// <summary>A non-finite coordinate/distance/normal (defensively ignored).</summary>
        NonFiniteSample = 2,
        /// <summary>The finger is not part of the declared necessary-joint mask.</summary>
        JointMaskExcluded = 3,
        /// <summary>The sample's truth source is not on the caller's accepted list.</summary>
        TruthSourceRefused = 4,
        /// <summary>A stale/out-of-order timestamp relative to the finger's last accepted sample.</summary>
        StaleTimestamp = 5,
    }

    /// <summary>
    /// GLM-H08-022: one immutable evidence line for one contact episode
    /// terminal. An episode opens with its first confirmed Down and closes
    /// with AT MOST ONE terminal (Up/Cancel) — the "one terminal" invariant
    /// is enforced HERE, at the evidence boundary, so replay can never
    /// produce a ghost second terminal for the same episode.
    /// </summary>
    public sealed class ContactEpisodeRecord
    {
        public long EpisodeId { get; }
        public FingerContactHand Hand { get; }
        public FingerContactFinger Finger { get; }
        /// <summary>The object the episode opened against.</summary>
        public int ObjectId { get; }
        /// <summary>Confirmed Down time (seconds, monotonic).</summary>
        public double DownTimeSeconds { get; }
        /// <summary>The frame sequence of the Down event (from the accepted state machine).</summary>
        public ulong DownSequence { get; }
        /// <summary>r3: the frame epoch bound at Down (evidence audit).</summary>
        public long DownFrameEpoch { get; }
        /// <summary>r3: the audited frame sequence bound at Down.</summary>
        public ulong DownFrameSequence { get; }
        /// <summary>Terminal time; only meaningful when <see cref="TerminalKnown"/>.</summary>
        public double TerminalTimeSeconds { get; }
        /// <summary>False = the episode is still open (terminal is an explicit UNKNOWN, never silent).</summary>
        public bool TerminalKnown { get; }
        /// <summary>Up / Cancel (with typed cancel reason) — null while open.</summary>
        public FingerContactEvent? Terminal { get; }

        public ContactEpisodeRecord(long episodeId, FingerContactHand hand, FingerContactFinger finger,
            int objectId, double downTimeSeconds, ulong downSequence,
            double terminalTimeSeconds, bool terminalKnown, FingerContactEvent? terminal,
            long downFrameEpoch = 0, ulong downFrameSequence = 0)
        {
            EpisodeId = episodeId;
            Hand = hand;
            Finger = finger;
            ObjectId = objectId;
            DownTimeSeconds = downTimeSeconds;
            DownSequence = downSequence;
            DownFrameEpoch = downFrameEpoch;
            DownFrameSequence = downFrameSequence;
            TerminalTimeSeconds = terminalTimeSeconds;
            TerminalKnown = terminalKnown;
            Terminal = terminal;
        }
    }

    /// <summary>
    /// GLM-H08-022: contact eligibility gate + replayable evidence log over
    /// the ACCEPTED <see cref="FingerContactStateMachine"/> (H08-021).
    ///
    ///  1. ELIGIBILITY SEPARATION — <see cref="EvaluateEligibility"/> decides
    ///     per sample whether it may reach the state machine at all
    ///     (validity, finite values, the caller's accepted truth-source set,
    ///     the per-(hand,finger) necessary-joint mask and monotonic time).
    ///     Display-only samples (excluded joints, refused sources) never
    ///     produce evidence.
    ///  2. ONE TERMINAL PER EPISODE — <see cref="Record"/> ingests the state
    ///     machine's drained events; a Down opens an episode id, and any
    ///     later terminal for the same (hand, finger) closes it EXACTLY
    ///     once. Duplicate/late terminals for an already-closed episode are
    ///     counted as replay anomalies and logged as typed refusals — never
    ///     written into the evidence log.
    ///  3. REPLAYABLE — the log is append-only with a 1-based episode
    ///     numbering; <see cref="ReplayTrace"/> reproduces the exact
    ///     Down→terminal lines for the frozen differential oracle corpus.
    /// </summary>
    public sealed class ContactEpisodeEvidenceLogger
    {
        readonly bool[,] _jointMask = new bool[2, 5];
        readonly HashSet<FingerContactTruthSource> _acceptedSources;
        readonly Dictionary<FingerContactHand, Dictionary<FingerContactFinger, double>> _lastAcceptedTime =
            new Dictionary<FingerContactHand, Dictionary<FingerContactFinger, double>>();
        readonly Dictionary<FingerContactHand, Dictionary<FingerContactFinger, long>> _openEpisodes =
            new Dictionary<FingerContactHand, Dictionary<FingerContactFinger, long>>();
        readonly List<ContactEpisodeRecord> _episodes = new List<ContactEpisodeRecord>();
        readonly List<string> _refusals = new List<string>();
        long _nextEpisodeId;
        int _ghostTerminalRefused;

        public ContactEpisodeEvidenceLogger(bool[,] jointMask = null,
            IEnumerable<FingerContactTruthSource> acceptedSources = null)
        {
            for (int h = 0; h < 2; h++)
            {
                for (int f = 0; f < 5; f++)
                {
                    _jointMask[h, f] = jointMask == null || (h < jointMask.GetLength(0) && f < jointMask.GetLength(1) && jointMask[h, f]);
                }
            }
            _acceptedSources = new HashSet<FingerContactTruthSource>();
            if (acceptedSources != null)
            {
                foreach (var s in acceptedSources)
                {
                    _acceptedSources.Add(s);
                }
            }
            else
            {
                // r2 review: InferredContact is NOT accepted by default —
                // inferred contact is a display concern, not evidence truth.
                _acceptedSources.Add(FingerContactTruthSource.EngineCollision);
                _acceptedSources.Add(FingerContactTruthSource.ExternalTruth);
            }
        }

        /// <summary>Append-only evidence log (one line per episode, open or closed).</summary>
        public IReadOnlyList<ContactEpisodeRecord> Episodes { get { return _episodes; } }

        /// <summary>Typed refusal lines for samples/terminals that produced no evidence.</summary>
        public IReadOnlyList<string> Refusals { get { return _refusals; } }

        /// <summary>Terminals refused because their episode was already closed (replay anomaly counter).</summary>
        public int GhostTerminalRefused { get { return _ghostTerminalRefused; } }

        /// <summary>Number of episodes currently open (Down without a terminal).</summary>
        public int OpenEpisodeCount
        {
            get
            {
                int n = 0;
                foreach (var kv in _openEpisodes)
                {
                    n += kv.Value.Count;
                }
                return n;
            }
        }

        /// <summary>
        /// Decides whether one sample is eligible to reach the contact state
        /// machine. Pure: no state mutation except the per-finger monotonic
        /// time watermark, which exists to REJECT stale samples deterministically.
        /// </summary>
        public ContactEligibilityReason EvaluateEligibility(in FingerContactSample s)
        {
            if (!s.Valid)
            {
                return ContactEligibilityReason.TrackingLost;
            }
            if (!Finite(s.SignedDistance) || !Finite(s.Point) || !Finite(s.Normal))
            {
                return ContactEligibilityReason.NonFiniteSample;
            }
            // r2 review: TIME finiteness is part of the sample contract — a
            // non-finite timestamp can neither watermark nor evidence.
            if (!Finite(s.Time))
            {
                return ContactEligibilityReason.NonFiniteSample;
            }
            if (!_jointMask[(int)s.Hand, (int)s.Finger])
            {
                return ContactEligibilityReason.JointMaskExcluded;
            }
            if (!_acceptedSources.Contains(s.TruthSource))
            {
                return ContactEligibilityReason.TruthSourceRefused;
            }
            if (_lastAcceptedTime.TryGetValue(s.Hand, out var perFinger) &&
                perFinger.TryGetValue(s.Finger, out double last) && s.Time <= last)
            {
                return ContactEligibilityReason.StaleTimestamp;
            }
            // r3 review: the REQUIRED-JOINT evidence GATES eligibility — a
            // finger whose latest audited frame is missing required joints
            // cannot start or continue an episode. A STALE frame (older
            // epoch or sequence than the latest recorded) also refuses: it
            // must never REPLACE the latest evidence.
            string channel = $"{s.Hand}/{s.Finger}";
            // r4 review: required joints DECLARED but never audited is not a
            // bypass — a channel with no recorded frame evidence yet cannot
            // open or continue an episode on the strength of missing data.
            if (_requiredChannels.Contains(channel) &&
                !_frameEpochByChannel.ContainsKey(channel))
            {
                return ContactEligibilityReason.TrackingLost;
            }
            if (_missingJointsByChannel.TryGetValue(channel, out var missingList) &&
                missingList.Count > 0)
            {
                // r3: the latest audited frame for this finger is missing
                // required joints — eligibility is GATED by the evidence.
                return ContactEligibilityReason.TrackingLost;
            }
            SetWatermark(s.Hand, s.Finger, s.Time);
            return ContactEligibilityReason.Eligible;
        }

        private Dictionary<FingerContactFinger, double> perFingerSafeSet(FingerContactHand h)
        {
            if (!_lastAcceptedTime.TryGetValue(h, out var d))
            {
                d = new Dictionary<FingerContactFinger, double>();
                _lastAcceptedTime[h] = d;
            }
            return d;
        }

        private void SetWatermark(FingerContactHand h, FingerContactFinger f, double t)
        {
            var d = perFingerSafeSet(h);
            d[f] = t;
        }

        /// <summary>
        /// Ingests ONE event batch drained from the accepted state machine
        /// (DrainEvents). Down opens an episode; Up/Cancel closes the
        /// finger's open episode EXACTLY once — a terminal without an open
        /// episode, or for an already-closed one, is a replay anomaly that
        /// is refused and counted, never logged as evidence.
        /// </summary>
        public void Record(IReadOnlyList<FingerContactEvent> events)
        {
            if (events == null)
            {
                return;
            }
            for (int i = 0; i < events.Count; i++)
            {
                RecordEvent(events[i]);
            }
        }

        public void RecordEvent(in FingerContactEvent e)
        {
            switch (e.Type)
            {
                case FingerContactEventType.Down:
                    OpenEpisode(e);
                    break;
                case FingerContactEventType.Up:
                case FingerContactEventType.Cancel:
                    CloseEpisode(e);
                    break;
                // Contact/Held are continuation notices: no evidence line of their own.
            }
        }

        private void OpenEpisode(in FingerContactEvent e)
        {
            var perFinger = OpenMap(e.Hand);
            if (perFinger.TryGetValue(e.Finger, out long existing))
            {
                // Defensive: the accepted state machine never double-Downs a
                // held finger, but replaying a truncated log could try.
                _refusals.Add($"GHOST_DOWN ep={existing} t={e.Time.ToString("R")} — double Down for an open episode");
                return;
            }
            long id = ++_nextEpisodeId;
            perFinger[e.Finger] = id;
            // r3 review: the episode binds to the EXACT frame (epoch + seq)
            // audited for this finger at Down time.
            _frameEpochByChannel.TryGetValue($"{e.Hand}/{e.Finger}", out var downEpoch);
            _frameSeqByChannel.TryGetValue($"{e.Hand}/{e.Finger}", out var downSeq);
            var record = new ContactEpisodeRecord(id, e.Hand, e.Finger, e.ObjectId, e.Time, e.Sequence,
                double.NaN, false, null, downEpoch, downSeq);
            _episodes.Add(record);
            _episodeById[id] = record;
        }

        private void CloseEpisode(in FingerContactEvent e)
        {
            var perFinger = OpenMap(e.Hand);
            if (!perFinger.TryGetValue(e.Finger, out long id))
            {
                // r-review: the accepted state machine also emits Cancel for
                // PENDING episodes (lost before confirmation / pre-confirm
                // object switch). Those never opened an evidence line, so the
                // Cancel is absorbed here — it is not a terminal of anything.
                // Only an UP without an open episode is a genuine ghost: Up
                // is only ever emitted from the confirmed-Down path, so a
                // replayed/duplicate Up is a real anomaly.
                if (e.Type == FingerContactEventType.Up)
                {
                    _ghostTerminalRefused++;
                    _refusals.Add($"GHOST_TERMINAL t={e.Time.ToString("R")} {e.Type} — no open episode for {e.Hand}/{e.Finger}");
                }
                return;
            }
            // r2 review: PRESERVE THE DOWN'S IDENTITY. The open episode A
            // was opened against ObjectId A; a terminal carrying a different
            // object id B must NOT close A and must NOT be recorded as B's
            // terminal — it is a typed refusal and A stays open with its
            // original identity.
            var openById = _episodeById[id];
            if (openById.ObjectId != e.ObjectId)
            {
                _refusals.Add($"IDENTITY_MISMATCH t={e.Time.ToString("R")} {e.Type} — " +
                    $"terminal obj={e.ObjectId} does not match open episode obj={openById.ObjectId}; episode preserved");
                return;
            }

            perFinger.Remove(e.Finger);
            // close the newest matching record (it is by construction the open one)
            for (int i = _episodes.Count - 1; i >= 0; i--)
            {
                if (_episodes[i].EpisodeId == id)
                {
                    if (_episodes[i].TerminalKnown)
                    {
                        // impossible by construction (id removed on close); kept as a hard stop
                        _ghostTerminalRefused++;
                        return;
                    }
                    _episodes[i] = new ContactEpisodeRecord(id, e.Hand, e.Finger, e.ObjectId,
                        _episodes[i].DownTimeSeconds, _episodes[i].DownSequence, e.Time, true, e,
                        _episodes[i].DownFrameEpoch, _episodes[i].DownFrameSequence);
                    return;
                }
            }
        }

        // r2 review: id -> record index map for identity-checked closure.
        readonly Dictionary<long, ContactEpisodeRecord> _episodeById =
            new Dictionary<long, ContactEpisodeRecord>();

        private Dictionary<FingerContactFinger, long> OpenMap(FingerContactHand h)
        {
            if (!_openEpisodes.TryGetValue(h, out var d))
            {
                d = new Dictionary<FingerContactFinger, long>();
                _openEpisodes[h] = d;
            }
            return d;
        }

        /// <summary>
        /// Replayable trace: one line per episode, Down→terminal (or
        /// OPEN when still held). Deterministic; feeds the frozen
        /// differential corpus comparison.
        /// </summary>
        public List<string> ReplayTrace()
        {
            var trace = new List<string>(_episodes.Count);
            foreach (var ep in _episodes)
            {
                string terminal = ep.TerminalKnown
                    ? $"{ep.Terminal.Value.Type}({ep.Terminal.Value.CancelReason})@{ep.Terminal.Value.Time.ToString("R")}"
                    : "OPEN";
                trace.Add($"EP {ep.EpisodeId} {ep.Hand}/{ep.Finger} obj={ep.ObjectId} " +
                          $"DOWN@{ep.DownTimeSeconds.ToString("R")} seq={ep.DownSequence} " +
                          $"epoch={ep.DownFrameEpoch} fseq={ep.DownFrameSequence} -> {terminal}");
            }
            return trace;
        }

        // r2 review: per-(hand,finger) REQUIRED joint mask and the last
        // observed VALID/MISSING joint positions + frame epoch/sequence, so
        // the evidence can be audited against the joint contract without
        // re-running the frame.
        readonly HashSet<string> _requiredJoints = new HashSet<string>();
        readonly HashSet<string> _requiredChannels = new HashSet<string>();
        readonly Dictionary<string, string> _jointEvidence = new Dictionary<string, string>();
        readonly Dictionary<string, long> _frameEpochByChannel = new Dictionary<string, long>();
        readonly Dictionary<string, ulong> _frameSeqByChannel = new Dictionary<string, ulong>();
        readonly Dictionary<string, List<int>> _missingJointsByChannel = new Dictionary<string, List<int>>();
        long _lastFrameEpoch;
        ulong _lastFrameSequence;

        /// <summary>
        /// r2 review: declares which joint ids (official 1..26) are REQUIRED
        /// for a (hand,finger) to be eligible. The evidence line records
        /// required/valid/missing per finger.
        /// </summary>
        public void DeclareRequiredJoints(FingerContactHand hand, FingerContactFinger finger,
            IEnumerable<int> officialJointIds)
        {
            _requiredChannels.Add($"{hand}/{finger}");
            foreach (var id in officialJointIds)
            {
                _requiredJoints.Add($"{hand}/{finger}/{id}");
            }
        }

        /// <summary>
        /// r2 review: records the frame's joint validity against the
        /// required mask for one (hand,finger) — the evidence line carries
        /// required/valid/missing counts and the frame epoch/sequence.
        /// </summary>
        public void RecordJointEvidence(FingerContactHand hand, FingerContactFinger finger,
            IList<TrackedJointSample> samples, long frameEpoch, ulong frameSequence)
        {
            int required = 0, valid = 0;
            var missing = new List<int>();
            for (int id = 1; id <= 26; id++)
            {
                if (!_requiredJoints.Contains($"{hand}/{finger}/{id}")) continue;
                required++;
                int idx = id - 1; // official id -> 0-based slot
                if (idx < samples.Count && samples[idx].IsValid) valid++;
                else missing.Add(id);
            }
            // r3 review: a STALE frame (older epoch, or same epoch with an
            // older sequence) must never REPLACE the latest evidence.
            string channel = $"{hand}/{finger}";
            if (_frameEpochByChannel.TryGetValue(channel, out var prevEpoch))
            {
                var prevSeq = _frameSeqByChannel[channel];
                // r4 review: an IDENTICAL frame identity (epoch + sequence)
                // must not overwrite the audited evidence either — only a
                // strictly ADVANCING identity may replace it. Otherwise a
                // different frame reusing the same stamps silently rewrites
                // the missing-joint record.
                if (frameEpoch == prevEpoch && frameSequence == prevSeq)
                {
                    _refusals.Add($"DUPLICATE_FRAME {channel} epoch={frameEpoch} seq={frameSequence} — " +
                        "identical frame identity cannot overwrite the audited evidence");
                    return;
                }
                if (frameEpoch < prevEpoch ||
                    (frameEpoch == prevEpoch && frameSequence < prevSeq))
                {
                    _refusals.Add($"STALE_FRAME {channel} epoch={frameEpoch} seq={frameSequence} — " +
                        "stale frame cannot replace the latest evidence");
                    return;
                }
            }
            _frameEpochByChannel[channel] = frameEpoch;
            _frameSeqByChannel[channel] = frameSequence;
            _missingJointsByChannel[channel] = missing;
            _lastFrameEpoch = frameEpoch;
            _lastFrameSequence = frameSequence;
            _jointEvidence[$"{hand}/{finger}"] =
                $"required={required} valid={valid} missing=[{string.Join(",", missing)}] " +
                $"epoch={frameEpoch} seq={frameSequence}";
        }

        /// <summary>r2 review: auditable joint-evidence line for (hand,finger), or "" when none.</summary>
        public string JointEvidenceOf(FingerContactHand hand, FingerContactFinger finger)
        {
            return _jointEvidence.TryGetValue($"{hand}/{finger}", out var line) ? line : "";
        }

        /// <summary>r2 review: last recorded frame epoch (evidence audit).</summary>
        public long LastFrameEpoch { get { return _lastFrameEpoch; } }

        /// <summary>r2 review: last recorded frame sequence (evidence audit).</summary>
        public ulong LastFrameSequence { get { return _lastFrameSequence; } }

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
