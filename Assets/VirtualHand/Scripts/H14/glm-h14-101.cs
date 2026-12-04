// GLM-H14-101 (P1): offline EEG/EMG decoder ingestion + low-dimensional
// intent display — the smallest complete software-only slice over the
// ACCEPTED H14-021 intent seam (IIntentSource / IntentPacket).
//
// What a user gains: the decoder's class decisions become a LOW-
// DIMENSIONAL DISPLAY the operator can read at a glance — per-class
// smoothed strength bars (0..1), the current winning class, and the
// bound provenance (modality label, decoder version, calibration epoch)
// carried verbatim from the accepted seam. No joint measurement is
// touched, no assistance command is produced: this is display-only.
//
// Ingestion discipline over the accepted seam:
//   - packets are drained through IIntentSource.TryRead() until dry;
//   - every packet passes the seam's own ValidateSchema/Validate gates;
//   - refused packets NEVER touch the display state (counted per refusal
//     code for the visualiser instead);
//   - display strengths are an EMA over class-id keying (deterministic
//     given the packet order), decaying toward zero when a class stops
//     appearing;
//   - ResetDisplay() restores the idle display for a new segment
//     (the decoder version/epoch re-bind is the caller's seam concern).
using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.H14
{
    /// <summary>Provenance labels for the display surface (distinct).</summary>
    public static class GLMH14101Provenance
    {
        /// <summary>Display derived from admitted decoder packets.</summary>
        public const string Intent = "intent";
        /// <summary>Display before any admitted packet (idle).</summary>
        public const string Idle = "idle";
    }

    /// <summary>The low-dimensional intent display snapshot (all copies out).</summary>
    public sealed class GLMH14101Display
    {
        readonly double[] _strengths;

        /// <summary>
        /// Defensive copy: the caller can cast the returned sequence back
        /// to an array and mutate it — the display snapshot must be
        /// immune (codex-review-20261204 defect).
        /// </summary>
        public IReadOnlyList<double> Strengths => (IReadOnlyList<double>)_strengths.Clone();
        /// <summary>Class id of the strongest bar (-1 when idle).</summary>
        public int WinnerClassId { get; }
        /// <summary>Provenance: "intent" once any packet was admitted, else "idle".</summary>
        public string StateProvenance { get; }
        /// <summary>The provenance block of the last admitted packet (verbatim from the seam).</summary>
        public string ModalityLabel { get; }
        public string DecoderVersion { get; }
        public int CalibrationEpoch { get; }

        internal GLMH14101Display(double[] strengths, int winnerClassId,
            string stateProvenance, string modalityLabel, string decoderVersion, int calibrationEpoch)
        {
            _strengths = strengths;
            WinnerClassId = winnerClassId;
            StateProvenance = stateProvenance;
            ModalityLabel = modalityLabel;
            DecoderVersion = decoderVersion;
            CalibrationEpoch = calibrationEpoch;
        }
    }

    public sealed class GLMH14101Runtime
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";

        readonly Intent.IIntentSource _source;
        readonly int[] _classIds;
        readonly double[] _strengths;
        readonly double _alpha; // EMA weight of the NEW sample (0..1]
        readonly int[] _refusals;

        string _modalityLabel;
        string _decoderVersion;
        int _calibrationEpoch;
        bool _hasProvenance;

        public GLMH14101Runtime(Intent.IIntentSource source, double smoothingAlpha)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            if (double.IsNaN(smoothingAlpha) || double.IsInfinity(smoothingAlpha)
                || smoothingAlpha <= 0.0 || smoothingAlpha > 1.0)
                throw new ArgumentException("smoothingAlpha must be within (0, 1]", nameof(smoothingAlpha));
            _alpha = smoothingAlpha;
            var classes = _source.DeclaredClasses;
            _classIds = new int[classes.Count];
            for (int i = 0; i < classes.Count; i++) _classIds[i] = classes[i];
            Array.Sort(_classIds);
            _strengths = new double[_classIds.Length];
            _refusals = new int[Enum.GetValues(typeof(Intent.IntentRefusalCode)).Length];
        }

        /// <summary>Per-refusal-code counters (index = (int)IntentRefusalCode), copies out.</summary>
        public int[] RefusalCounts => (int[])_refusals.Clone();

        int ClassIndex(int classId)
        {
            int lo = 0, hi = _classIds.Length - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (_classIds[mid] == classId) return mid;
                if (_classIds[mid] < classId) lo = mid + 1;
                else hi = mid - 1;
            }
            return -1;
        }

        /// <summary>
        /// Drains the source (TryRead until dry), admits schema/segment-valid
        /// packets, updates the EMA display strengths and records refusal
        /// counts for refused ones. Returns the number of ADMITTED packets.
        /// </summary>
        public int UpdateDisplay()
        {
            int admitted = 0;
            while (true)
            {
                var read = _source.TryRead();
                if (!read.Ok)
                    break; // source drained
                var code = _source.Validate(read.Packet);
                if (code != Intent.IntentRefusalCode.None)
                {
                    _refusals[(int)code]++;
                    continue; // refused packets never touch the display
                }
                admitted++;
                _modalityLabel = read.Packet.ModalityLabel;
                _decoderVersion = read.Packet.DecoderVersion;
                _calibrationEpoch = read.Packet.CalibrationEpoch;
                _hasProvenance = true;

                int idx = ClassIndex(read.Packet.ClassId);
                // The seam's allow-list guarantees membership, but the
                // display never invents a bar for an unknown class.
                if (idx < 0) continue;
                for (int i = 0; i < _strengths.Length; i++)
                    _strengths[i] *= 1.0 - _alpha; // decay every bar
                _strengths[idx] += (1.0 - _strengths[idx]) * _alpha; // EMA toward 1
                if (_strengths[idx] > 1.0) _strengths[idx] = 1.0;
            }
            return admitted;
        }

        /// <summary>The current low-dimensional display snapshot (all copies out).</summary>
        public GLMH14101Display CurrentDisplay()
        {
            // r2-honesty: an idle display (no admitted packet yet) has NO
            // winner — an all-equal zero bar is not an intent decision.
            if (!_hasProvenance)
                return new GLMH14101Display(
                    (double[])_strengths.Clone(), -1,
                    GLMH14101Provenance.Idle, null, null, 0);
            int winner = -1;
            double best = -1.0;
            for (int i = 0; i < _strengths.Length; i++)
                if (_strengths[i] > best) { best = _strengths[i]; winner = i; }
            return new GLMH14101Display(
                (double[])_strengths.Clone(),
                winner >= 0 ? _classIds[winner] : -1,
                GLMH14101Provenance.Intent, _modalityLabel, _decoderVersion, _calibrationEpoch);
        }

        /// <summary>Restores the idle display (a new segment re-binds provenance at the seam).</summary>
        public void ResetDisplay()
        {
            Array.Clear(_strengths, 0, _strengths.Length);
            _modalityLabel = null;
            _decoderVersion = null;
            _calibrationEpoch = 0;
            _hasProvenance = false;
            Array.Clear(_refusals, 0, _refusals.Length);
        }
    }
}
