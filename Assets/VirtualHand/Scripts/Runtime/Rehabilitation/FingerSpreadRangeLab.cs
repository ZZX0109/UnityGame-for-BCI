// GLM-H17-144 r2 (review 2026-12-09-0052): the bilateral observed
// spread/adduction RANGE training layer over the accepted H17-132
// proximal-axis pair-splay estimator. R2 points closed:
//  - SIDE+PAIR KEY: every range/band is keyed by (side, pairName) and
//    left/right same-name pairs are distinct entries — the side is
//    never lost through the estimator's transient state.
//  - VALIDATE BEFORE COMMIT: a sample runs the full gate chain
//    (drift, staleness) BEFORE its signed value is committed to the
//    accumulated min/max — a refused sample can never widen the
//    observed range.
//  - OUTSIDE-TO-INSIDE + MONOTONIC ELAPSED DWELL WITH GAP CAP: a band
//    only accrues dwell after a real outside-to-inside transition,
//    the dwell accrues the elapsed time between accepted in-band
//    samples (capped per sample), and any out-of-band or gap-capped
//    sample restarts it.
//  - OPERATOR RUNTIME: side/pair/band selection and start/reset
//    keyboard controls (documented scheme) + a runtime sampling loop
//    riding the accepted authorized route, so the saved scene scores
//    from operator input alone.
// Software simulation only - no patient measurement.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingerSpreadRangeLab : MonoBehaviour
    {
        [Tooltip("The accepted H17-132 pair-splay geometry lab (the " +
                 "estimator this training composes).")]
        public FingerSplayGeometryLab geometryLab;

        [Tooltip("The authorized ingress host the operator response " +
                 "frames submit through (serialized by the builder).")]
        public VirtualHandHost host;

        [Tooltip("The production authorized router whose snapshot " +
                 "gates the response provenance.")]
        public HandInputRouter inputRouter;

        [Tooltip("The in-scene readout panel the operator reads " +
                 "(published after every accepted sample).")]
        public TextMesh readoutLabel;

        [Tooltip("Continuous seconds inside the target band required " +
                 "before the band scores.")]
        public float dwellSeconds = 0.5f;

        [Tooltip("Maximum seconds between two accepted in-band " +
                 "samples before the dwell restarts (sample-gap cap).")]
        public float maxSampleGapSeconds = 2f;

        /// <summary>Accumulated observed range of one pair (degrees,
        /// relative to that pair's frozen neutral splay). Keyed by
        /// (Side, PairName) — left/right same-name pairs stay distinct.
        /// </summary>
        public class PairRange
        {
            public HandSide Side;
            public string PairName;
            public float NeutralSplayDeg;
            public float MinDeg;
            public float MaxDeg;
            public int Samples;
        }

        /// <summary>A configured target band for one pair.</summary>
        public class TargetBand
        {
            public HandSide Side;
            public string PairName;
            public float MinDeg;   // signed change vs neutral
            public float MaxDeg;
            public bool Armed;     // outside: waiting for an entry
            public bool Achieved;
            public float DwellSeconds;
            public int DwellSamples;
            // r3 (review R2): the dwell may only start after an
            // OUT-OF-BAND sample was observed for THIS side+pair+band -
            // an always-inside sequence from arm time never scores
            public bool HasObservedOutside;
            // H17-146: the operator attempt order (1-based) - which
            // committed target this band is in the operator's script
            public int Attempt;
        }

        readonly List<PairRange> _ranges = new List<PairRange>();
        readonly List<TargetBand> _bands = new List<TargetBand>();

        public IReadOnlyList<PairRange> Ranges => _ranges;
        public IReadOnlyList<TargetBand> Bands => _bands;

        public string LastRefusal { get; private set; } =
            string.Empty;

        /// <summary>True while the runtime sampling loop is active.
        /// </summary>
        public bool RuntimeRunning => _runtimeRunning;
        bool _runtimeRunning;
        double _lastRuntimeObserve;
        double _lastSampleTime;

        // keys are (side, pairName) — never the pair name alone
        PairRange RangeOf(HandSide side, string pairName)
        {
            foreach (var r in _ranges)
                if (r.Side == side && r.PairName == pairName) return r;
            return null;
        }

        /// <summary>(r2) The live pair key as "side/pairName" for
        /// readouts and trace.</summary>
        public string ActivePairKey()
        {
            if (geometryLab == null) return string.Empty;
            return geometryLab.ActiveSide + "/" + geometryLab.PairName;
        }

        /// <summary>Arms one pair on the composed geometry lab and
        /// freezes its neutral splay as the zero of the signed range.
        /// </summary>
        public bool ArmPair(HandSide side, int spreadControl)
        {
            if (geometryLab == null)
            {
                LastRefusal = "geometry-lab-missing";
                return false;
            }
            if (!geometryLab.SelectSideAndSpreadPair(side, spreadControl))
            {
                LastRefusal = "arm-refused " + geometryLab.LastRefusal;
                return false;
            }
            if (!geometryLab.SampleActualFingerGeometry())
            {
                LastRefusal = "neutral-sample-refused " +
                              geometryLab.LastRefusal;
                return false;
            }
            var range = new PairRange
            {
                Side = side,
                PairName = geometryLab.PairName,
                NeutralSplayDeg = geometryLab.SplayAngleDeg,
                MinDeg = 0f,
                MaxDeg = 0f,
                Samples = 0,
            };
            // r2: keyed by (side, pairName) — same-name pairs on
            // opposite hands are distinct entries
            _ranges.RemoveAll(r => r.Side == side &&
                                   r.PairName == range.PairName);
            _ranges.Add(range);
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Configures a graded target band (signed splay
        /// change in degrees vs the pair's neutral) for one side's
        /// pair.</summary>
        public bool ConfigureTargetBand(HandSide side, string pairName,
            float minDeg, float maxDeg)
        {
            var range = RangeOf(side, pairName);
            if (range == null)
            {
                LastRefusal = "pair-not-armed " + side + "/" + pairName;
                return false;
            }
            if (float.IsNaN(minDeg) || float.IsNaN(maxDeg) ||
                maxDeg <= minDeg || Mathf.Abs(maxDeg) > 90f ||
                Mathf.Abs(minDeg) > 90f)
            {
                LastRefusal = "invalid-band";
                return false;
            }
            // H17-146: a replaced band KEEPS its attempt order (the
            // operator nudging the bounds is the same target being
            // refined, not a new attempt); a fresh band appends as a
            // new attempt. Either way the dwell restarts from zero -
            // the old band object (with its accrued dwell) is gone.
            TargetBand previous = null;
            foreach (var b in _bands)
                if (b.Side == side && b.PairName == pairName)
                {
                    previous = b;
                    break;
                }
            var attempt = previous != null ? previous.Attempt
                : NextAttempt();
            _bands.RemoveAll(b => b.Side == side &&
                                  b.PairName == pairName);
            _bands.Add(new TargetBand
            {
                Side = side,
                PairName = pairName,
                MinDeg = minDeg,
                MaxDeg = maxDeg,
                Armed = false,
                Attempt = attempt,
            });
            LastRefusal = string.Empty;
            return true;
        }

        int NextAttempt()
        {
            // r2 (review R1): GLOBAL 1-based attempt order - the
            // operator's keying sequence across BOTH sides, not a
            // per-side counter (two keyed bands read attempt 1,2)
            int max = 0;
            foreach (var b in _bands)
                if (b.Attempt > max)
                    max = b.Attempt;
            return max + 1;
        }

        /// <summary>H17-146: live operator band-bound entry. The E/D
        /// keys move the LOWER bound, the up/down arrows move the
        /// UPPER bound of the current side+pair's band by +-1 degree,
        /// clamped to [-90,90] and validated min&lt;max through the
        /// existing ConfigureTargetBand (typed refusals on inverted or
        /// out-of-limit bounds). A nudge replaces the band object, so
        /// any accrued dwell restarts - a target change can never
        /// carry dwell credit across.</summary>
        public bool NudgeBand(float lowerDelta, float upperDelta)
        {
            var side = _operatorSide;
            var pairName = CurrentPairName();
            var band = BandOf(side, pairName);
            if (band == null)
            {
                // no band yet: open a 15-degree band around neutral,
                // then apply the nudge to it
                if (!ConfigureTargetBand(side, pairName, -7.5f, 7.5f))
                    return false;
                band = BandOf(side, pairName);
            }
            var min = Mathf.Clamp(band.MinDeg + lowerDelta, -90f, 90f);
            var max = Mathf.Clamp(band.MaxDeg + upperDelta, -90f, 90f);
            return ConfigureTargetBand(side, pairName, min, max);
        }

        /// <summary>r3 (review R2): submits ONE authorized MANUAL
        /// frame carrying the requested spread intent — the composer
        /// slews the ACTUAL bones to it, so the scored readback is a
        /// real response, never a silent no-op store write.</summary>
        public bool SubmitSpreadIntent(float spread01)
        {
            if (host == null || inputRouter == null)
            {
                LastRefusal = "authorized-ingress-not-wired";
                return false;
            }
            if (!inputRouter.gameObject.activeSelf)
                inputRouter.gameObject.SetActive(true);
            if (_grant == null &&
                !host.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual,
                    "spread-range.operator", out _grant, out _))
            {
                LastRefusal = "operator-grant-refused";
                return false;
            }
            var controls =
                new float[HandJointLab.ControlChannelCount];
            for (int i = 3; i < 20; i += 4)
                controls[i] = 0.5f;
            controls[19] = 0.5f;
            // r4 (review r3): the spread INTENT is the training
            // semantics - 0 = fully closed, 1 = the widest abduction.
            // The Elena spread control CLOSES as its value grows (0.6
            // reads a SMALLER inter-finger angle than the 0.5
            // baseline), so the intent maps INVERTED onto the raw
            // control over the full 0..1 range: intent 1 drives the
            // control to 0 (maximum abduction), intent 0 drives it to
            // 1 (fully closed).
            controls[SpreadControls[_pairCursor]] =
                1f - Mathf.Clamp01(spread01);
            // r6 (review r4): remember the intent so the distal probe
            // holds the identical raw spread control
            _heldSpread01 = Mathf.Clamp01(spread01);
            _revision++;
            var seat = _operatorSide == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                seat, AuthorizedHandInputSource.Manual,
                "spread-range.operator", 1L, _revision,
                Time.realtimeSinceStartupAsDouble, controls);
            if (!host.TrySubmitAuthorizedInput(_grant, frame, out _))
            {
                LastRefusal = "spread-frame-rejected";
                return false;
            }
            return true;
        }

        /// <summary>r4 (review r3): submits one authorized frame that
        /// holds the current spread and bends ONE distal probe channel -
        /// the drift-gate trigger for the saved-scene positive once the
        /// router has claimed the drivers (a plain SetControl is a
        /// silent no-op then).</summary>
        public bool SubmitDistalFlexionProbe(int controlIndex,
            float value)
        {
            if (host == null || inputRouter == null)
            {
                LastRefusal = "authorized-ingress-not-wired";
                return false;
            }
            if (!inputRouter.gameObject.activeSelf)
                inputRouter.gameObject.SetActive(true);
            if (_grant == null &&
                !host.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual,
                    "spread-range.operator", out _grant, out _))
            {
                LastRefusal = "operator-grant-refused";
                return false;
            }
            var controls =
                new float[HandJointLab.ControlChannelCount];
            for (int i = 3; i < 20; i += 4)
                controls[i] = 0.5f;
            controls[19] = 0.5f;
            // r6 (review r4): hold the IDENTICAL raw spread value the
            // held intent maps to (intent i maps to raw 1-i). The old
            // hardcoded 0.5 silently CHANGED the spread whenever the
            // held intent was not 0.5 - the "distal-only" probe was
            // not distal-only.
            controls[SpreadControls[_pairCursor]] = 1f - _heldSpread01;
            controls[controlIndex] = Mathf.Clamp01(value);
            _revision++;
            var seat = _operatorSide == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                seat, AuthorizedHandInputSource.Manual,
                "spread-range.operator", 1L, _revision,
                Time.realtimeSinceStartupAsDouble, controls);
            if (!host.TrySubmitAuthorizedInput(_grant, frame, out _))
            {
                LastRefusal = "flexion-probe-rejected";
                return false;
            }
            return true;
        }

        /// <summary>One training sample. r2 ORDER: every gate runs
        /// BEFORE the signed value is committed to the accumulated
        /// range — a refused sample can never widen the observed
        /// range. The band dwell requires a real outside-to-inside
        /// transition, accrues the monotonic elapsed time between
        /// accepted in-band samples capped per sample, and restarts on
        /// any out-of-band or gap-capped sample.</summary>
        public bool ObserveRangeSample()
        {
            if (geometryLab == null || _ranges.Count == 0)
            {
                LastRefusal = "no-armed-pair";
                return false;
            }
            // r3 (review R2): the dwell clock is the REALTIME domain -
            // in batchmode the unscaled Time clock does not advance
            // between manual samples, so elapsed dwell could never
            // reach the requirement (the r2 sample-count workaround
            // was the symptom); realtimeSinceStartup is the same
            // trusted monotonic domain the authorized frame
            // TimestampS uses
            var now = Time.realtimeSinceStartupAsDouble;
            if (_lastSampleTime > 0 && now <= _lastSampleTime)
            {
                LastRefusal = "duplicate-timestamp";
                return false;
            }
            var sampleGap = _lastSampleTime > 0
                ? now - _lastSampleTime : 0.0;

            if (!geometryLab.SampleActualFingerGeometry())
            {
                LastRefusal = "sample-refused " +
                              geometryLab.LastRefusal;
                return false;
            }

            var range = RangeOf(geometryLab.ActiveSide,
                geometryLab.PairName);
            if (range == null)
            {
                LastRefusal = "range-missing";
                return false;
            }
            var signed = geometryLab.SplayAngleDeg -
                         range.NeutralSplayDeg;

            // r2: the accepted six-joint distal-flexion drift gate
            // runs BEFORE the range commit
            if (geometryLab.FlexionDriftDeg >
                geometryLab.flexionDriftLimitDeg)
            {
                LastRefusal = "drift-exceeded " + geometryLab
                    .FlexionDriftDeg.ToString("0.#",
                        CultureInfo.InvariantCulture);
                return false;
            }

            // ---- all gates passed: commit the signed observation ----
            range.MinDeg = Mathf.Min(range.MinDeg, signed);
            range.MaxDeg = Mathf.Max(range.MaxDeg, signed);
            range.Samples++;

            foreach (var band in _bands)
            {
                if (band.Side != range.Side ||
                    band.PairName != range.PairName)
                {
                    continue;
                }
                var inside = signed >= band.MinDeg &&
                             signed <= band.MaxDeg;
                if (!inside)
                {
                    // r3 (review R2): an out-of-band sample latches the
                    // outside observation for this side+pair+band and
                    // re-arms the entry gate
                    band.HasObservedOutside = true;
                    band.Armed = false;
                    band.DwellSeconds = 0f;
                    band.DwellSamples = 0;
                    continue;
                }
                // r3: the dwell may only accrue AFTER an observed
                // outside sample; the first in-band sample then opens
                // the dwell window (no elapsed credit on entry)
                if (!band.HasObservedOutside || !band.Armed)
                {
                    band.Armed = true;
                    band.DwellSeconds = 0f;
                    band.DwellSamples = 0;
                    continue;
                }
                // r2: the sample-gap cap restarts the dwell when the
                // interval between in-band samples exceeds the cap
                if (sampleGap > maxSampleGapSeconds)
                {
                    band.DwellSeconds = 0f;
                    band.DwellSamples = 0;
                    continue;
                }
                var elapsed = sampleGap;
                band.DwellSeconds += (float)elapsed;
                band.DwellSamples++;
                // r3 (review R2): achievement requires REAL monotonic
                // elapsed dwell time >= dwellSeconds - a sample count
                // alone can never substitute for wall-clock time (10
                // rapid samples in 0.01 s stay unachieved); the cap in
                // the gap gate above bounds each credited interval
                if (band.DwellSeconds >= dwellSeconds)
                    band.Achieved = true;
            }
            _lastSampleTime = now;
            LastRefusal = string.Empty;
            if (readoutLabel != null) readoutLabel.text = BuildReadout();
            return true;
        }

        /// <summary>Reads the accumulated signed range of one pair.
        /// </summary>
        public bool TryGetRange(HandSide side, string pairName,
            out float minDeg, out float maxDeg)
        {
            minDeg = maxDeg = 0f;
            var r = RangeOf(side, pairName);
            if (r == null) return false;
            minDeg = r.MinDeg;
            maxDeg = r.MaxDeg;
            return true;
        }

        /// <summary>(Spec: EvaluateTrial.) Read-only: any achieved
        /// target band proves the graded sustained control.</summary>
        public bool AnyBandAchieved()
        {
            foreach (var b in _bands)
                if (b.Achieved) return true;
            return false;
        }

        /// <summary>r2: the live operator readout — side/pair key,
        /// observed range, band dwell and the last refusal.</summary>
        public string BuildReadout()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("SPREAD RANGE - operator training");
            // r3 (review R2): the visible key legend - this lab's
            // keys are disjoint from the geometry lab's scheme
            sb.AppendLine("keys: [ ] side | Q/C pair | F/D lower bound" +
                " | up/down upper bound | Z/V width | N new | G run | T reset");
            foreach (var r in _ranges)
            {
                sb.Append(r.Side).Append("/").Append(r.PairName);
                sb.Append(" range=[").Append(r.MinDeg.ToString(
                    "0.##", CultureInfo.InvariantCulture));
                sb.Append(",").Append(r.MaxDeg.ToString(
                    "0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("] deg");
            }
            foreach (var b in _bands)
            {
                sb.Append("attempt ").Append(b.Attempt).Append(": band ")
                    .Append(b.Side).Append("/")
                    .Append(b.PairName).Append(" [")
                    .Append(b.MinDeg.ToString("0.#",
                        CultureInfo.InvariantCulture));
                sb.Append(",").Append(b.MaxDeg.ToString("0.#",
                    CultureInfo.InvariantCulture));
                sb.Append("] dwell=").Append(b.DwellSeconds
                    .ToString("0.##", CultureInfo.InvariantCulture))
                    .Append("s achieved=").Append(b.Achieved);
                sb.AppendLine();
            }
            sb.Append("refusal=").Append(string.IsNullOrEmpty(
                LastRefusal) ? "-" : LastRefusal);
            return sb.ToString();
        }

        /// <summary>r2: the machine-readable session trace — the
        /// (side, pair) ranges and band dwell states as pure JSON
        /// (no prose outside the object) ending with the
        /// software-only banner.</summary>
        public string ExportTrace()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\n  \"task\": \"GLM-H17-144\",\n");
            sb.Append("  \"ranges\": [\n");
            for (var i = 0; i < _ranges.Count; i++)
            {
                var r = _ranges[i];
                sb.Append("    {\"side\": \"").Append(r.Side)
                    .Append("\", \"pair\": \"").Append(r.PairName)
                    .Append("\", \"minDeg\": ").Append(r.MinDeg
                        .ToString("0.##", CultureInfo
                            .InvariantCulture))
                    .Append(", \"maxDeg\": ").Append(r.MaxDeg
                        .ToString("0.##", CultureInfo
                            .InvariantCulture))
                    .Append(", \"samples\": ").Append(r.Samples)
                    .Append(" }");
                if (i < _ranges.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append("  ],\n  \"bands\": [\n");
            for (var i = 0; i < _bands.Count; i++)
            {
                var b = _bands[i];
                sb.Append("    {\"side\": \"").Append(b.Side)
                    .Append("\", \"pair\": \"").Append(b.PairName)
                    .Append("\", \"attempt\": ").Append(b.Attempt)
                    .Append(", \"minDeg\": ").Append(b.MinDeg
                        .ToString("0.#", CultureInfo
                            .InvariantCulture))
                    .Append(", \"maxDeg\": ").Append(b.MaxDeg
                        .ToString("0.#", CultureInfo
                            .InvariantCulture))
                    .Append(", \"dwellSeconds\": ").Append(b
                        .DwellSeconds.ToString("0.##", CultureInfo
                            .InvariantCulture))
                    .Append(", \"dwellSamples\": ").Append(b
                        .DwellSamples)
                    .Append(", \"achieved\": ").Append(b.Achieved
                        ? "true" : "false")
                    .Append(" }");
                if (i < _bands.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append("  ],\n");
            sb.Append("  \"lastRefusal\": \"").Append(
                LastRefusal ?? string.Empty).Append("\",\n");
            sb.Append("  \"banner\": \"software simulation only - " +
                      "no patient measurement or clinical claim\"\n");
            sb.Append("}");
            return sb.ToString();
        }

        /// <summary>(Spec: Reset.) Clears ranges, bands and dwell.
        /// </summary>
        public void Reset()
        {
            _ranges.Clear();
            _bands.Clear();
            _lastSampleTime = 0;
            _runtimeRunning = false;
            LastRefusal = "reset";
        }

        // ---- r2 (review 2026-12-09-0052): OPERATOR RUNTIME — the
        // documented keyboard scheme (side [ ], pair Q/W cycle, band
        // Z/X narrow/widen, N arm band, Space start/stop the runtime
        // sampling, R reset) plus a runtime sampling loop that rides
        // the accepted authorized route at the documented cadence.

        [Tooltip("Seconds between runtime samples while running.")]
        public float observeCadence = 0.05f;

        [Tooltip("Spread control the Q/W cycling starts from.")]
        public int firstSpreadControl = 7;
        int _pairCursor;
        HandSide _operatorSide = HandSide.Right;
        AuthorizedHandInputGrant _grant;
        long _revision;
        // r6 (review r4): the last submitted spread INTENT - the
        // distal probe must hold the SAME raw control value the held
        // intent maps to, or the "distal-only" negative silently
        // changes the spread too
        float _heldSpread01 = 0.5f;

        static readonly int[] SpreadControls = { 7, 11, 15 };

        /// <summary>Processes one operator key press (Update maps
        /// Input.GetKeyDown 1:1; batchmode drives HandleKey directly).
        /// </summary>
        public void HandleKey(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.LeftBracket:
                    ArmOperator(HandSide.Left);
                    return;
                case KeyCode.RightBracket:
                    ArmOperator(HandSide.Right);
                    return;
                case KeyCode.Q:
                    CyclePair(-1);
                    return;
                // r3 (review R2): C replaces W for pair-cycling - W is
                // the accepted geometry lab's hold-to-spread drive in
                // the SAME saved scene, and one key must never drive
                // two actions
                case KeyCode.C:
                    CyclePair(1);
                    return;
                case KeyCode.Z:
                    AdjustBand(-5f);
                    return;
                // r3: V replaces X for band widening (X is the
                // geometry lab's reset)
                case KeyCode.V:
                    AdjustBand(5f);
                    return;
                // H17-146: live operator band-bound entry - F/D move
                // the LOWER bound, the arrows move the UPPER bound.
                // r3: F replaces E (the geometry lab's evaluate).
                case KeyCode.F:
                    NudgeBand(1f, 0f);
                    return;
                case KeyCode.D:
                    NudgeBand(-1f, 0f);
                    return;
                case KeyCode.UpArrow:
                    NudgeBand(0f, 1f);
                    return;
                case KeyCode.DownArrow:
                    NudgeBand(0f, -1f);
                    return;
                case KeyCode.N:
                    ArmBand();
                    return;
                // r3: G replaces Space for the runtime toggle (Space
                // is the geometry lab's sample action)
                case KeyCode.G:
                    _runtimeRunning = !_runtimeRunning;
                    LastRefusal = _runtimeRunning
                        ? "runtime-started" : "runtime-stopped";
                    return;
                // r4 (review R3): T replaces R for reset - R is the
                // accepted geometry lab's SelectRight in the SAME
                // saved scene, and one key must never drive two
                // actions
                case KeyCode.T:
                    Reset();
                    return;
            }
        }

        void ArmOperator(HandSide side)
        {
            _operatorSide = side;
            _pairCursor = 0;
            ArmPair(side, SpreadControls[_pairCursor]);
        }

        void CyclePair(int direction)
        {
            _pairCursor = (_pairCursor + direction + SpreadControls
                               .Length) % SpreadControls.Length;
            ArmPair(_operatorSide, SpreadControls[_pairCursor]);
        }

        void AdjustBand(float delta)
        {
            // widen/narrow the current pair's band by the delta,
            // keeping a 5-degree minimum width
            var side = _operatorSide;
            foreach (var b in _bands)
            {
                if (b.Side != side ||
                    b.PairName != CurrentPairName()) continue;
                var width = Mathf.Max(5f, (b.MaxDeg - b.MinDeg)
                                              + delta * 2f);
                var mid = (b.MaxDeg + b.MinDeg) * 0.5f;
                ConfigureTargetBand(side, b.PairName,
                    mid - width * 0.5f, mid + width * 0.5f);
                return;
            }
            // no band yet: open a 15-degree band centered on neutral
            ConfigureTargetBand(side, CurrentPairName(),
                -7.5f, 7.5f);
        }

        void ArmBand()
        {
            // marking the current band "armed" is implicit: it starts
            // outside and scores after a real entry; this key just
            // (re)opens the default band if none exists
            if (BandOf(_operatorSide, CurrentPairName()) == null)
                ConfigureTargetBand(_operatorSide, CurrentPairName(),
                    -7.5f, 7.5f);
            LastRefusal = "band-armed";
        }

        string CurrentPairName()
        {
            var side = _operatorSide;
            var pair = SpreadControls[_pairCursor];
            // the pair name the estimator produces for this control
            foreach (var r in _ranges)
                if (r.Side == side &&
                    r.PairName.Contains(PairStem(pair)))
                    return r.PairName;
            return PairStem(pair) + "-" + PairStem(pair);
        }

        static string PairStem(int spreadControl)
        {
            // index-middle (7), middle-ring (11), ring-little (15)
            switch (spreadControl)
            {
                case 7: return "0-1";
                case 11: return "1-2";
                case 15: return "2-3";
                default: return "0-1";
            }
        }

        TargetBand BandOf(HandSide side, string pairName)
        {
            foreach (var b in _bands)
                if (b.Side == side && b.PairName == pairName) return b;
            return null;
        }

        /// <summary>r2: the runtime sampling loop — while running, the
        /// lab itself submits the held spread posture through the
        /// accepted authorized route and observes at the documented
        /// cadence; the saved scene scores from operator input alone.
        /// </summary>
        void Update()
        {
            // r2 (review R1): real operator keyboard input reaches
            // HandleKey through the component Update - no test call
            // required. The source predicate is a parameter so the
            // same pump is testable in batchmode (where the real
            // Input always reports false).
            PumpKeyboard(k => Input.GetKeyDown(k));
            if (!_runtimeRunning) return;
            var now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastRuntimeObserve < observeCadence) return;
            _lastRuntimeObserve = now;
            SubmitHeldPosture();
            ObserveRangeSample();
        }

        /// <summary>r2 (review R1): the ONE place operator keys are
        /// pumped. The live scene calls it from Update with the real
        /// Input.GetKeyDown predicate; tests inject a synthetic
        /// predicate to drive the same path WITHOUT calling
        /// HandleKey directly. Order matches the documented scheme:
        /// side [ ], pair Q/W, band bounds E/D and arrows, N, Space,
        /// R.</summary>
        public void PumpKeyboard(Func<KeyCode, bool> keyDown)
        {
            if (keyDown == null) return;
            // source guard: operator keys are only accepted while
            // this lab owns the authorized route (the ingress is
            // wired), never from a scene without it
            if (host == null || inputRouter == null) return;
            foreach (var k in OperatorKeys)
                if (keyDown(k)) HandleKey(k);
        }

        /// <summary>The operator key map, in the documented order.
        /// r3/r4 (reviews R2/R3): every key is DISJOINT from the
        /// accepted geometry lab's keyboard scheme (L/R/1-3/Space/E/
        /// X/W) so one key can never drive two scene actions. Public
        /// so the acceptance suite can assert the disjointness.</summary>
        public static readonly KeyCode[] OperatorKeys =
        {
            KeyCode.LeftBracket, KeyCode.RightBracket,
            KeyCode.Q, KeyCode.C,
            KeyCode.F, KeyCode.D,
            KeyCode.UpArrow, KeyCode.DownArrow,
            KeyCode.Z, KeyCode.V,
            KeyCode.N, KeyCode.G, KeyCode.T,
        };

        void SubmitHeldPosture()
        {
            if (host == null || inputRouter == null) return;
            if (!inputRouter.gameObject.activeSelf)
                inputRouter.gameObject.SetActive(true);
            if (_grant == null &&
                !host.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual,
                    "spread-range.operator", out _grant, out _))
            {
                LastRefusal = "operator-grant-refused";
                return;
            }
            var controls = new float[HandJointLab.ControlChannelCount];
            controls[3] = 0.5f; controls[7] = 0.5f;
            controls[11] = 0.5f; controls[15] = 0.5f;
            controls[19] = 0.5f;
            var spreadControl = SpreadControls[_pairCursor];
            // hold the current spread posture (the store value the
            // operator last set on this control)
            controls[spreadControl] =
                geometryLab.JointLab.GetControl(_operatorSide,
                    spreadControl);
            _revision++;
            var seat = _operatorSide == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                seat, AuthorizedHandInputSource.Manual,
                "spread-range.operator", 1L, _revision,
                Time.realtimeSinceStartupAsDouble, controls);
            host.TrySubmitAuthorizedInput(_grant, frame, out _);
        }
    }
}
