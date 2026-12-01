using System;
using System.Collections.Generic;
using System.Linq;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-021: offline HID truth contract. Key events stay SEPARATE
    /// from finger identity and from virtual contact — an HID press says
    /// nothing about which finger pressed it and nothing about whether a
    /// virtual fingertip is touching a virtual key. Typed verdicts carry
    /// the refusal reason for every non-admitted event; provenance stays
    /// on the measurement/prediction/inference/assistance/final lattice
    /// and is never conflated.
    /// </summary>
    public enum HidTruthKind
    {
        Press = 0,
        Release = 1,
        Repeat = 2,
        Chord = 3,
    }

    /// <summary>Provenance lattice for HID truth (kept separate by design).</summary>
    public enum HidTruthProvenance
    {
        Measurement = 0,
        Prediction = 1,
        Inference = 2,
        Assistance = 3,
        FinalOutput = 4,
    }

    /// <summary>Typed refusal reasons for non-admitted HID events.</summary>
    public enum HidTruthRefusal
    {
        None = 0,
        /// <summary>The event's clock reading is outside the adapter's admitted window.</summary>
        ClockMismatch = 1,
        /// <summary>A release/repeat arrived with no matching open press.</summary>
        OrphanRelease = 2,
        /// <summary>Unsupported finger attribution — HID truth carries NO finger identity.</summary>
        FingerAttributionRefused = 3,
        /// <summary>A duplicate press for a key that is already down (bounce).</summary>
        DuplicatePress = 4,
        /// <summary>A chord member is missing or unsupported.</summary>
        ChordIncomplete = 5,
        /// <summary>Structurally invalid input (empty key, non-finite time).</summary>
        Malformed = 6,
    }

    /// <summary>One raw HID event as recorded by a source (or a synthetic fixture).</summary>
    public struct HidRawEvent
    {
        public HidTruthKind Kind;
        /// <summary>Keyboard key identity, e.g. "Q", "Backspace", "LeftShift". Never a finger.</summary>
        public string Key;
        /// <summary>Event time in seconds on the source clock.</summary>
        public double TimeSeconds;
        /// <summary>Source-declared provenance of the raw event.</summary>
        public HidTruthProvenance Provenance;
        /// <summary>Optional finger attribution carried by the SOURCE — the contract refuses to propagate it.</summary>
        public string AttributedFinger;
    }

    /// <summary>One admitted truth event (key events only — no finger identity, no contact).</summary>
    public struct HidTruthEvent
    {
        public HidTruthKind Kind;
        public string Key;
        /// <summary>Adapter-adjusted time (seconds, adapter clock) — see HidTruthReplayAdapter.</summary>
        public double TimeSeconds;
        public HidTruthProvenance Provenance;
        /// <summary>Chord members in canonical order when Kind == Chord; otherwise empty.</summary>
        public string[] ChordKeys;
    }

    /// <summary>
    /// Offline replay adapter: admits raw HID events into typed truth
    /// events or typed refusals. Keeps key events separate from finger
    /// identity and virtual contact; bounce and clock policy are explicit.
    /// </summary>
    public sealed class HidTruthReplayAdapter
    {
        readonly double _maxClockSkewSeconds;
        readonly HashSet<string> _openPresses = new HashSet<string>(StringComparer.Ordinal);
        readonly string[] _supportedChordKeys;

        /// <summary>Refusals recorded while replaying (typed, ordered).</summary>
        public List<(HidRawEvent Event, HidTruthRefusal Reason)> Refusals { get; } =
            new List<(HidRawEvent, HidTruthRefusal)>();

        /// <summary>Admitted truth events, in admission order.</summary>
        public List<HidTruthEvent> TruthEvents { get; } = new List<HidTruthEvent>();

        /// <summary>
        /// Creates the adapter. <paramref name="maxClockSkewSeconds"/> is the
        /// admitted |event time − reference time| window;
        /// <paramref name="supportedChordKeys"/> restricts which keys may
        /// form chords (default: LeftShift/RightShift).
        /// </summary>
        public HidTruthReplayAdapter(double maxClockSkewSeconds = 0.25,
            string[] supportedChordKeys = null)
        {
            // r3 review: a NaN skew makes |event − reference| > skew always
            // false, silently disabling the clock gate — refuse it here
            if (!IsFinite(maxClockSkewSeconds) || maxClockSkewSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(maxClockSkewSeconds),
                    $"clock skew window must be finite and non-negative, got {maxClockSkewSeconds}");
            _maxClockSkewSeconds = maxClockSkewSeconds;
            _supportedChordKeys = supportedChordKeys ?? new[] { "LeftShift", "RightShift" };
        }

        /// <summary>
        /// Feeds one raw event. Returns the admitted truth event or null
        /// (refusal recorded in <see cref="Refusals"/>). The adapter clock
        /// is the caller-provided reference time.
        /// </summary>
        public HidTruthEvent? Feed(HidRawEvent raw, double referenceTimeSeconds)
        {
            // structural validation first
            if (string.IsNullOrEmpty(raw.Key) ||
                !IsFinite(raw.TimeSeconds) || !IsFinite(referenceTimeSeconds))
                return Refuse(raw, HidTruthRefusal.Malformed);

            // r2 review: unsupported provenance values are refused at the
            // boundary — the lattice has exactly five rungs; anything else
            // (out-of-range cast, future lattice additions not yet
            // supported) never reaches the truth stream
            if (raw.Provenance < HidTruthProvenance.Measurement ||
                raw.Provenance > HidTruthProvenance.FinalOutput)
                return Refuse(raw, HidTruthRefusal.Malformed);

            // finger attribution is refused, never propagated: HID truth
            // stays separate from finger identity and virtual contact
            if (!string.IsNullOrEmpty(raw.AttributedFinger))
                return Refuse(raw, HidTruthRefusal.FingerAttributionRefused);

            // clock gate: |event − reference| within the declared window
            if (Math.Abs(raw.TimeSeconds - referenceTimeSeconds) > _maxClockSkewSeconds)
                return Refuse(raw, HidTruthRefusal.ClockMismatch);

            switch (raw.Kind)
            {
                case HidTruthKind.Press:
                    if (!_openPresses.Add(raw.Key))
                        return Refuse(raw, HidTruthRefusal.DuplicatePress); // bounce
                    return Admit(raw);

                case HidTruthKind.Release:
                    if (!_openPresses.Remove(raw.Key))
                        return Refuse(raw, HidTruthRefusal.OrphanRelease);
                    return Admit(raw);

                case HidTruthKind.Repeat:
                    if (!_openPresses.Contains(raw.Key))
                        return Refuse(raw, HidTruthRefusal.OrphanRelease);
                    return Admit(raw);

                case HidTruthKind.Chord:
                    // r2 review: chord membership is enforced against the
                    // CONFIGURED supported set AND the actually-held keys.
                    // A lone LeftShift must not fabricate a
                    // LeftShift+RightShift chord whose member was never
                    // pressed — the partner pair is only legal when BOTH
                    // modifiers are genuinely held.
                    if (!_openPresses.Contains(raw.Key))
                        return Refuse(raw, HidTruthRefusal.ChordIncomplete);
                    if (!_supportedChordKeys.Contains(raw.Key))
                        return Refuse(raw, HidTruthRefusal.ChordIncomplete);

                    string partner = OtherModifier(raw.Key);
                    string[] chordKeys;
                    if (_openPresses.Contains(partner))
                    {
                        // r3 review: the modifier-pair fast path must ALSO
                        // enforce configured membership — a pressed partner
                        // outside supportedChordKeys is not a legal member
                        if (!_supportedChordKeys.Contains(partner))
                            return Refuse(raw, HidTruthRefusal.ChordIncomplete);
                        // modifier pair: both shifts genuinely held
                        chordKeys = new[] { raw.Key, partner };
                    }
                    else
                    {
                        // modifier + co-held member: the FIRST other held key
                        // that the configuration supports as a chord member
                        string member = null;
                        foreach (var open in _openPresses)
                        {
                            if (open == raw.Key) continue;
                            if (!_supportedChordKeys.Contains(open)) continue;
                            member = open;
                            break;
                        }
                        if (member == null)
                            return Refuse(raw, HidTruthRefusal.ChordIncomplete);
                        chordKeys = new[] { raw.Key, member };
                    }
                    return Admit(raw, chordKeys: chordKeys);

                default:
                    return Refuse(raw, HidTruthRefusal.Malformed);
            }
        }

        /// <summary>Keys currently held down (adapter view).</summary>
        public IReadOnlyCollection<string> OpenPresses => _openPresses;

        string OtherModifier(string key) =>
            key == "LeftShift" ? "RightShift" : "LeftShift";


        HidTruthEvent Admit(HidRawEvent raw, string[] chordKeys = null)
        {
            var truth = new HidTruthEvent
            {
                Kind = raw.Kind,
                Key = raw.Key,
                TimeSeconds = raw.TimeSeconds,
                Provenance = raw.Provenance,
                ChordKeys = chordKeys ?? Array.Empty<string>(),
            };
            TruthEvents.Add(truth);
            return truth;
        }

        HidTruthEvent? Refuse(HidRawEvent raw, HidTruthRefusal reason)
        {
            Refusals.Add((raw, reason));
            return null;
        }

        static bool IsFinite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
    }
}
