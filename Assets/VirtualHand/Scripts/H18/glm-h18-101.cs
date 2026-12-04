// GLM-H18-101 (P0, LONG-TERM-V112-101): Unity recording/replay tool with
// source/authority and error visualisation metadata — the smallest
// complete software-only slice over the accepted H18-012 frame contract
// semantics (26-slot hand frames, per-slot validity, provenance labels).
//
// What a user gains: a session can be RECORDED frame-by-frame with every
// frame carrying (a) WHICH source produced it and its authority verdict,
// (b) the per-slot validity mask, and (c) typed error entries that a
// visualiser can colour per slot. REPLAY is bounded: the recorded
// timestamps are a strictly increasing watermark, so a replay cannot
// emit a frame out of order; the recording seals into an immutable,
// checksummed snapshot that reports its own source/authority/error mix.
//
// Deterministic and software-only: no asset database, no hardware — a
// recording is an in-memory sealed artefact with a SHA-256-ish digest
// (FNV-1a 64, dependency-free) so two identical sessions seal identically.
using System;
using System.Collections.Generic;
using System.Text;

namespace Neuralife.VirtualHand.H18
{
    /// <summary>Source/authority labels carried per recorded frame (distinct).</summary>
    public static class GLMH18101Provenance
    {
        public const string Device = "device";
        public const string Replay = "replay";
        public const string Manual = "manual";
    }

    /// <summary>Authority verdict for a recorded frame.</summary>
    public enum GLMH18101Authority
    {
        /// <summary>The frame's source held the authority lease.</summary>
        Authoritative,
        /// <summary>The frame was served while another source held the lease.</summary>
        DisplayOnly,
    }

    /// <summary>
    /// Rework 3 (backlog review): what class of control payload the frame
    /// carries. The three classes are recorded INDEPENDENTLY — a frame may
    /// carry raw measured values, derived (computed/filtered) values,
    /// assist (system-generated) values, or any combination; the consumer
    /// never has to guess a payload's origin.
    /// </summary>
    public enum GLMH18101ControlClass
    {
        /// <summary>Measured directly from the tracking source (raw).</summary>
        Raw = 0,
        /// <summary>Computed by the pipeline from raw inputs (filtered, retargeted).</summary>
        Derived = 1,
        /// <summary>System-generated support motion (assistance layer).</summary>
        Assist = 2,
    }

    /// <summary>A typed, visualisable error on one joint slot of one frame.</summary>
    public sealed class GLMH18101FrameError
    {
        public int JointId { get; }
        /// <summary>Typed code for the visualiser (e.g. "non-finite", "stale").</summary>
        public string Code { get; }
        public GLMH18101FrameError(int jointId, string code)
        {
            if (jointId < 1 || jointId > 26)
                throw new ArgumentException("jointId must be 1..26", nameof(jointId));
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("error code must be non-empty", nameof(code));
            JointId = jointId;
            Code = code;
        }
    }

    /// <summary>One immutable recorded frame snapshot.</summary>
    public sealed class GLMH18101RecordedFrame
    {
        public double TimestampSeconds { get; }
        public string Source { get; }
        public GLMH18101Authority Authority { get; }
        readonly bool[] _validity;
        readonly List<GLMH18101FrameError> _errors;

        internal GLMH18101RecordedFrame(double timestamp, string source,
            GLMH18101Authority authority, bool[] validity,
            IReadOnlyList<GLMH18101FrameError> errors,
            Dictionary<GLMH18101ControlClass, ControlPayload> payloadCopy)
        {
            TimestampSeconds = timestamp;
            Source = source;
            Authority = authority;
            // r2: DEFENSIVE SNAPSHOT IN — the caller's arrays/lists are copied
            // at the boundary so later external mutation cannot reach the
            // stored frame (immutable artefact by construction).
            _validity = validity != null ? (bool[])validity.Clone()
                : throw new ArgumentNullException(nameof(validity));
            _errors = new List<GLMH18101FrameError>(errors ?? Array.Empty<GLMH18101FrameError>());
            _payloads = payloadCopy ?? new Dictionary<GLMH18101ControlClass, ControlPayload>();
        }

        /// <summary>26-slot validity mask (index = jointId − 1); defensive copy OUT.</summary>
        public bool[] Validity => (bool[])_validity.Clone();

        /// <summary>Per-frame errors; defensive copy OUT as a new list.</summary>
        public IReadOnlyList<GLMH18101FrameError> Errors => _errors.AsReadOnly();

        // ---- rework 3: the MOTION PAYLOAD (replayable, recomputable) ----

        /// <summary>
        /// 26-slot per-joint control payload for ONE class (index =
        /// jointId − 1): the values a consumer re-drives a hand skeleton
        /// with. Null when the frame carries no payload of this class.
        /// Defensive copy OUT.
        /// </summary>
        public float[] Payload(GLMH18101ControlClass cls)
        {
            return _payloads.TryGetValue(cls, out var p) ? p.Payload() : null;
        }

        /// <summary>Whether ANY motion payload is present (true = replayable).</summary>
        public bool HasMotionPayload => _payloads.Count > 0;

        /// <summary>The payload classes this frame carries (independent).</summary>
        public IReadOnlyList<GLMH18101ControlClass> PayloadClasses
        {
            get
            {
                var list = new List<GLMH18101ControlClass>();
                foreach (var kv in _payloads)
                    list.Add(kv.Key);
                return list;
            }
        }

        readonly Dictionary<GLMH18101ControlClass, ControlPayload> _payloads
            = new Dictionary<GLMH18101ControlClass, ControlPayload>();

        /// <summary>Immutable stored payload; copy OUT on every read.</summary>
        internal sealed class ControlPayload
        {
            readonly float[] _values;
            internal GLMH18101ControlClass Class { get; }
            internal ControlPayload(float[] values, GLMH18101ControlClass cls)
            {
                _values = values;
                Class = cls;
            }
            internal float[] Payload() => (float[])_values.Clone();
        }

        internal void Attach(GLMH18101ControlClass cls, ControlPayload payload)
        {
            _payloads[cls] = payload;
        }
    }

    /// <summary>The sealed, immutable recording (digest + summary metadata).</summary>
    public sealed class GLMH18101Recording
    {
        public IReadOnlyList<GLMH18101RecordedFrame> Frames { get; }
        /// <summary>FNV-1a 64 over the canonical frame text — identical sessions seal identically.</summary>
        public string Digest { get; }
        public int FrameCount => Frames.Count;
        public int ErrorCount { get; }

        internal GLMH18101Recording(IReadOnlyList<GLMH18101RecordedFrame> frames,
            string digest, int errorCount)
        {
            Frames = frames;
            Digest = digest;
            ErrorCount = errorCount;
        }

        /// <summary>
        /// Visualisation summary a UI can colour directly: per-source frame
        /// counts and per-error-code counts (both defensive copies out).
        /// </summary>
        public void Summarise(out Dictionary<string, int> framesPerSource,
            out Dictionary<string, int> errorsPerCode)
        {
            framesPerSource = new Dictionary<string, int>();
            errorsPerCode = new Dictionary<string, int>();
            foreach (var f in Frames)
            {
                if (!framesPerSource.TryGetValue(f.Source, out var n))
                    framesPerSource[f.Source] = 1;
                else
                    framesPerSource[f.Source] = n + 1;
                foreach (var e in f.Errors)
                {
                    if (!errorsPerCode.TryGetValue(e.Code, out var m))
                        errorsPerCode[e.Code] = 1;
                    else
                        errorsPerCode[e.Code] = m + 1;
                }
            }
        }
    }

    public sealed class GLMH18101Runtime
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";
        const int JointCount = 26;

        readonly List<GLMH18101RecordedFrame> _frames =
            new List<GLMH18101RecordedFrame>();
        double _watermark = double.NegativeInfinity;
        bool _sealed;
        int _errorCount;

        /// <summary>
        /// Records one frame. The timestamp must be strictly increasing
        /// (a recording is an ordered timeline — duplicates/regressions are
        /// refused); the validity mask must be exactly 26 slots; the source
        /// must be a typed provenance label. Errors are validated on entry.
        /// <paramref name="controlPayload"/> (rework 3) is the OPTIONAL
        /// motion payload: 26 per-joint control values recorded under the
        /// given class (raw/derived/assist are recorded independently via
        /// separate Record calls on the same timestamp is NOT allowed —
        /// one frame per timestamp, several classes per frame through
        /// <see cref="AddPayload"/>). A frame with a payload is REPLAYABLE:
        /// replay re-serves it verbatim so a hand skeleton can be re-driven.
        /// </summary>
        public void Record(double timestampSeconds, string source,
            GLMH18101Authority authority, bool[] validity,
            IReadOnlyList<GLMH18101FrameError> errors,
            GLMH18101ControlClass controlClass = GLMH18101ControlClass.Raw,
            float[] controlPayload = null)
        {
            // r3: validate the payload BEFORE touching the timeline.
            var payloadCopy = ValidateAndCopyPayload(controlClass, controlPayload);
            RecordCore(timestampSeconds, source, authority, validity, errors, payloadCopy);
        }

        /// <summary>
        /// Rework 3: attaches ONE MORE independently-classed control
        /// payload to the LAST recorded frame (raw/derived/assist live
        /// side by side on the same frame). The frame must not already
        /// carry that class; the payload shape rules are the same as in
        /// <see cref="Record"/>. Sealed recordings are immutable.
        /// </summary>
        public void AddPayload(GLMH18101ControlClass controlClass, float[] controlPayload)
        {
            if (_sealed)
                throw new InvalidOperationException("the recording is sealed");
            if (_frames.Count == 0)
                throw new InvalidOperationException("no frame to attach to");
            var payloadCopy = ValidateAndCopyPayload(controlClass, controlPayload);
            var last = _frames[_frames.Count - 1];
            if (last.Payload(controlClass) != null)
                throw new ArgumentException(
                    $"the frame already carries a {controlClass} payload", nameof(controlClass));
            last.Attach(controlClass, payloadCopy);
        }

        void RecordCore(double timestampSeconds, string source,
            GLMH18101Authority authority, bool[] validity,
            IReadOnlyList<GLMH18101FrameError> errors,
            GLMH18101RecordedFrame.ControlPayload payload)
        {
            if (_sealed)
                throw new InvalidOperationException("sealed");
            if (double.IsNaN(timestampSeconds) || double.IsInfinity(timestampSeconds))
                throw new ArgumentException("timestamp must be finite", nameof(timestampSeconds));
            if (timestampSeconds <= _watermark)
                throw new ArgumentException(
                    $"timestamp {timestampSeconds:0.###} must be strictly after the last recorded {_watermark:0.###}",
                    nameof(timestampSeconds));
            if (source != GLMH18101Provenance.Device
                && source != GLMH18101Provenance.Replay
                && source != GLMH18101Provenance.Manual)
                throw new ArgumentException(
                    "source must be a typed label (device|replay|manual)", nameof(source));
            if (validity == null || validity.Length != JointCount)
                throw new ArgumentException(
                    $"the validity mask is {JointCount} slots, got {(validity?.Length ?? 0)}",
                    nameof(validity));
            foreach (var e in errors ?? Array.Empty<GLMH18101FrameError>())
                if (e == null)
                    throw new ArgumentException("error entries cannot be null", nameof(errors));
            // r2: the authority verdict must be a defined enum value —
            // undefined casts like (GLMH18101Authority)42 are refused.
            if (authority != GLMH18101Authority.Authoritative
                && authority != GLMH18101Authority.DisplayOnly)
                throw new ArgumentException(
                    "authority must be a defined enum value", nameof(authority));

            var copiedErrors = new List<GLMH18101FrameError>(errors ?? Array.Empty<GLMH18101FrameError>());
            var payloadMap = new Dictionary<GLMH18101ControlClass, GLMH18101RecordedFrame.ControlPayload>();
            if (payload != null)
                payloadMap[payload.Class] = payload; // r3: the Record-supplied payload rides on the new frame
            _frames.Add(new GLMH18101RecordedFrame(
                timestampSeconds, source, authority, (bool[])validity.Clone(), copiedErrors, payloadMap));
            _errorCount += copiedErrors.Count;
            _watermark = timestampSeconds;
        }

        GLMH18101RecordedFrame.ControlPayload ValidateAndCopyPayload(
            GLMH18101ControlClass controlClass, float[] controlPayload)
        {
            if (controlPayload == null)
                return null; // metadata-only frame (back-compat)
            if (controlClass != GLMH18101ControlClass.Raw
                && controlClass != GLMH18101ControlClass.Derived
                && controlClass != GLMH18101ControlClass.Assist)
                throw new ArgumentException(
                    "control class must be a defined value", nameof(controlClass));
            if (controlPayload.Length != JointCount)
                throw new ArgumentException(
                    $"the control payload is {JointCount} slots (one per joint), got {controlPayload.Length}",
                    nameof(controlPayload));
            foreach (var v in controlPayload)
                if (float.IsNaN(v) || float.IsInfinity(v))
                    throw new ArgumentException(
                        "control values must be finite", nameof(controlPayload));
            return new GLMH18101RecordedFrame.ControlPayload((float[])controlPayload.Clone(), controlClass);
        }

        /// <summary>Frames recorded so far and not yet sealed away.</summary>
        public int SealableFrameCount => _sealed ? 0 : _frames.Count;

        /// <summary>
        /// Rework 3 convenience: replays a SEALED recording into a fresh
        /// runtime (the recorded motion payload rides along verbatim) and
        /// reports the re-served frame through <paramref name="first"/> —
        /// the round-trip a recomputability check needs.
        /// </summary>
        public int ReplayVia(GLMH18101Recording recording, out GLMH18101RecordedFrame first)
        {
            if (recording == null) throw new ArgumentNullException(nameof(recording));
            GLMH18101RecordedFrame captured = null;
            int n = 0;
            double served = double.NegativeInfinity;
            foreach (var f in recording.Frames)
            {
                if (f.TimestampSeconds <= served)
                    throw new InvalidOperationException("replay order corruption");
                var replayPayloads = new Dictionary<GLMH18101ControlClass, GLMH18101RecordedFrame.ControlPayload>();
                foreach (var cls in f.PayloadClasses)
                {
                    float[] vals = f.Payload(cls);
                    if (vals != null)
                        replayPayloads[cls] = new GLMH18101RecordedFrame.ControlPayload(vals, cls);
                }
                var frame = new GLMH18101RecordedFrame(
                    f.TimestampSeconds, GLMH18101Provenance.Replay,
                    f.Authority, f.Validity, f.Errors, replayPayloads);
                if (captured == null) captured = frame;
                served = f.TimestampSeconds;
                n++;
            }
            first = captured;
            return n;
        }

        /// <summary>Seals the recording into an immutable artefact.</summary>
        public GLMH18101Recording Seal()
        {
            if (_sealed) throw new InvalidOperationException("already sealed");
            if (_frames.Count == 0)
                throw new InvalidOperationException("cannot seal an empty recording");
            _sealed = true;
            return new GLMH18101Recording(
                _frames.AsReadOnly(), ComputeDigest(), _errorCount);
        }

        string ComputeDigest()
        {
            var sb = new StringBuilder();
            foreach (var f in _frames)
            {
                // r4: locale-switch regression — every numeric digest field
                // formats invariantly, so a decimal-comma culture cannot
                // change the artefact identity.
                sb.Append(f.TimestampSeconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
                  .Append(f.Source).Append('|').Append(f.Authority).Append('|');
                foreach (bool v in f.Validity) sb.Append(v ? '1' : '0');
                sb.Append('|');
                foreach (var e in f.Errors)
                    sb.Append(e.JointId).Append(':').Append(e.Code).Append(';');
                sb.Append('\n');
                // r3: the motion payload is part of the artefact identity -
                // classes in enum order, values invariant-culture.
                foreach (GLMH18101ControlClass cls in Enum.GetValues(typeof(GLMH18101ControlClass)))
                {
                    float[] vals = f.Payload(cls);
                    if (vals == null) continue;
                    sb.Append('|').Append(cls).Append(':');
                    foreach (float v in vals)
                        sb.Append(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
                }
            }
            // FNV-1a 64 — dependency-free, deterministic across runs.
            ulong hash = 14695981039346656037UL;
            foreach (char c in sb.ToString())
            {
                hash ^= c;
                hash *= 1099511628211UL;
            }
            return hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// REPLAY: serves the recorded frames in order through a consumer
        /// delegate, with a strictly-advancing watermark of its own — a
        /// replayed timeline can never emit a frame twice or out of order,
        /// and every served frame is labelled provenance "replay".
        /// </summary>
        public int Replay(Action<GLMH18101RecordedFrame> consumeFrame)
        {
            if (consumeFrame == null) throw new ArgumentNullException(nameof(consumeFrame));
            double served = double.NegativeInfinity;
            int count = 0;
            foreach (var f in _frames)
            {
                if (f.TimestampSeconds <= served)
                    throw new InvalidOperationException("replay order corruption");
                // r3: the payload map rides along - a replayed frame is
                // fully re-drivable (same motion data, replay provenance).
                var replayPayloads = new Dictionary<GLMH18101ControlClass, GLMH18101RecordedFrame.ControlPayload>();
                foreach (var cls in f.PayloadClasses)
                {
                    float[] vals = f.Payload(cls);
                    if (vals != null)
                        replayPayloads[cls] = new GLMH18101RecordedFrame.ControlPayload(vals, cls);
                }
                consumeFrame(new GLMH18101RecordedFrame(
                    f.TimestampSeconds, GLMH18101Provenance.Replay,
                    f.Authority, f.Validity, f.Errors, replayPayloads));
                served = f.TimestampSeconds;
                count++;
            }
            return count;
        }
    }
}
