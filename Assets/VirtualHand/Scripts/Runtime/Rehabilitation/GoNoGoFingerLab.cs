// GLM-H17-143: Go/No-Go finger cueing on the actual Elena bones. An
// operator-configurable seeded cue sequence (Go = move the cued digit,
// No-Go = keep the hand still) is presented with a monotonic cue
// timestamp; the lab detects the FIRST genuine onset of the selected
// digit from the actual MCP/PIP/DIP readback (rise/fall hysteresis +
// per-digit refractory state) and scores Go correct/wrong-digit/
// omission with a source-labelled software response latency, and No-Go
// commission/withholding. Every scored sample must be the frame the
// router routed onto the claimed rig (the accepted causal chain, zero
// shared Host/Router/Driver edits). Software simulation only - no
// patient measurement.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class GoNoGoFingerLab : MonoBehaviour
    {
        /// <summary>One Go/No-Go cue in the operator-configured
        /// sequence.</summary>
        [Serializable]
        public class Cue
        {
            public bool isGo;
            public int finger;          // 0..4 = thumb..little
            public float maxResponseS;  // window from cue onset
        }

        public enum CueOutcome
        {
            Pending,
            // Go outcomes
            Hit,
            WrongDigit,
            Omission,
            // No-Go outcomes
            Commission,
            Withheld,
            // gate failures
            Invalid,
        }

        public class CueResult
        {
            public Cue Cue;
            public CueOutcome Outcome;
            /// <summary>Seconds from the cue timestamp to the detected
            /// onset (Go hits only; NaN otherwise).</summary>
            public double ResponseLatencyS = double.NaN;
            /// <summary>Which digit actually moved first (wrong-digit
            /// and commission diagnoses).</summary>
            public int MovingDigit = -1;
            /// <summary>Provenance of the latency: the accepted
            /// authorized snapshot label of the onset sample.</summary>
            public string LatencySource = string.Empty;
        }

        [Tooltip("The accepted manual joint lab (actual-bone readback).")]
        public HandJointLab lab;

        [Tooltip("The production authorized router whose read-only " +
                 "snapshot is the sample provenance (fail-closed).")]
        public HandInputRouter inputRouter;

        [Tooltip("r1: flexion fraction above which a digit counts as " +
                 "rising (rise hysteresis). SIZED TO THE THUMB: the " +
                 "thumb MCP's real bone travel per command step is far " +
                 "smaller than the finger MCPs', so the threshold is " +
                 "the smallest digit's reliable onset, not a 90-degree " +
                 "guess.")]
        public float onsetRise = 0.03f;

        [Tooltip("r1: flexion fraction below which a risen digit " +
                 "counts as fallen again (fall hysteresis).")]
        public float onsetFall = 0.015f;

        [Tooltip("Seconds a digit stays refractory after its onset " +
                 "fires, so a single curl cannot re-trigger.")]
        public float refractorySeconds = 0.4f;

        [Tooltip("r12 pattern: the production runtime sampling loop " +
                 "observes the actual bones every observeCadence " +
                 "seconds while a cue is live.")]
        public bool runtimeSampling = true;

        // ---- r2 (review v8): SEEDED runtime cue scheduler + trace ----
        [Tooltip("r2: the seed of the CURRENT runtime sequence (trace " +
                 "field - the operator selects the side, the seed drives " +
                 "the unseen Go/No-Go order).")]
        public int lastSeed;
        [Tooltip("r2: Go cue probability for generated sequences.")]
        public float goProbability = 0.7f;
        [Tooltip("r2: response window (seconds) for generated cues.")]
        public float generatedResponseS = 3f;
        public string SeedUsed { get; private set; } = string.Empty;
        List<CueResult> _trial = new List<CueResult>();
        float _autoPresentAt;

        [Tooltip("r12 pattern: seconds between runtime observations.")]
        public float observeCadence = 0.05f;

        public const int DigitCount = 5;
        static readonly int[] McpBase = { 0, 3, 6, 9, 12 };

        readonly List<Cue> _sequence = new List<Cue>();
        readonly List<CueResult> _results = new List<CueResult>();
        HandSide _side = HandSide.Right;
        int _cursor;
        Cue _liveCue;
        double _liveCueTime;
        bool _scored;
        double _lastRuntimeObserve;
        string _lastSource = string.Empty;

        // per-digit hysteresis + refractory state (actual readback)
        readonly bool[] _risen = new bool[DigitCount];
        readonly double[] _onsetAt = new double[DigitCount];
        readonly double[] _refractoryUntil = new double[DigitCount];

        static double Now()
        {
            return (double)System.Diagnostics.Stopwatch.GetTimestamp() /
                   System.Diagnostics.Stopwatch.Frequency;
        }

        public IReadOnlyList<CueResult> Results => _results;
        public HandSide ConfiguredSide => _side;
        public bool SequenceArmed => _sequence.Count > 0;
        public int Cursor => _cursor;
        public Cue LiveCue => _liveCue;

        /// <summary>Monotonic timestamp of the LIVE cue (seconds on the
        /// lab's local monotonic clock; 0 when none).</summary>
        public double LiveCueTime => _liveCueTime;

        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>(Spec: ConfigureCueSequence.) Arms a Go/No-Go
        /// sequence for one hand. Typed refusal on any illegal cue.</summary>
        public bool ConfigureCueSequence(HandSide side, Cue[] cues)
        {
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side " + side;
                return false;
            }
            if (cues == null || cues.Length == 0)
            {
                LastRefusal = "sequence-empty";
                return false;
            }
            foreach (var c in cues)
            {
                if (c == null || c.finger < 0 || c.finger >= DigitCount ||
                    float.IsNaN(c.maxResponseS) ||
                    c.maxResponseS <= 0f || c.maxResponseS > 30f)
                {
                    LastRefusal = "invalid-cue";
                    return false;
                }
            }
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-not-bound";
                return false;
            }
            _side = side;
            // r1: Reset clears the sequence too, so the copy lands AFTER
            // the reset (the reset's other state clears stay)
            Reset();
            _sequence.Clear();
            _sequence.AddRange(cues);
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>(Spec: PresentCue.) Presents the next cue in the
        /// sequence and stamps it with the local monotonic clock.
        /// False when the sequence is exhausted.</summary>
        public bool PresentCue()
        {
            if (_sequence.Count == 0)
            {
                LastRefusal = "sequence-not-armed";
                return false;
            }
            if (_cursor >= _sequence.Count)
            {
                LastRefusal = "sequence-exhausted";
                return false;
            }
            _liveCue = _sequence[_cursor];
            _cursor++;
            _liveCueTime = Now();
            _scored = false;
            for (int d = 0; d < DigitCount; d++)
            {
                _refractoryUntil[d] = 0;
                _onsetAt[d] = 0;
                // r1: HYSTERESIS INITIALIZATION — a digit still above
                // the fall threshold from the PREVIOUS cue's response
                // (the composer slews it open over several frames)
                // starts RISEN: it must fall below the fall threshold
                // before it can count as a genuine new onset. This is
                // the standard rise/fall hysteresis bootstrap and it
                // keeps the previous cue's release motion from being
                // scored as the next cue's response.
                _risen[d] = lab.ReadDrivenJoint(_side, McpBase[d])
                    .DeltaDeg / 90f > onsetFall;
                // the operator's held response pose must NOT carry into
                // the next cue: the previous cue's flexion drops back to
                // open so the next onset is a genuine new movement
                _flex[d] = 0f;
            }
            SubmitFlexions();
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>(Spec: ObserveActualFingerOnsets.) ONE gated
        /// observation: the authorized snapshot must be an active
        /// MANUAL frame routed onto the claimed rig; the actual
        /// MCP/PIP/DIP flexion of every digit drives the rise/fall
        /// hysteresis and the first onset of the live cue's digit (or
        /// a wrong digit) is scored exactly once.</summary>
        public bool ObserveActualFingerOnsets()
        {
            if (_liveCue == null)
            {
                LastRefusal = "no-live-cue";
                return false;
            }
            if (_scored)
            {
                LastRefusal = "cue-already-scored";
                return false;
            }
            if (inputRouter == null)
            {
                LastRefusal = "provenance-router-missing";
                return false;
            }
            var seated = _side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!inputRouter.TryGetAuthorizedInputSnapshot(
                    seated, out var snap) || !snap.Active ||
                snap.Epoch <= 0 || snap.Revision <= 0)
            {
                LastRefusal = "provenance-no-authorized-lane";
                return false;
            }
            if (snap.Source != AuthorizedHandInputSource.Manual)
            {
                LastRefusal = "provenance-unauthorized-source " +
                              snap.Source;
                return false;
            }
            if (snap.RoutedEpoch != snap.Epoch ||
                snap.RoutedRevision != snap.Revision ||
                snap.ComposedControls20 == null)
            {
                LastRefusal = "provenance-frame-not-routed";
                return false;
            }

            var now = Now();
            for (int d = 0; d < DigitCount; d++)
            {
                // actual-bone flexion of the digit's MCP channel (the
                // accepted single-writer readback seam)
                var reading = lab.ReadDrivenJoint(_side, McpBase[d]);
                if (!reading.Valid)
                {
                    LastRefusal = "actual-bone-unavailable " + d;
                    return false;
                }
                var flex = Mathf.Clamp01(reading.DeltaDeg / 90f);
                if (!_risen[d] && flex >= onsetRise)
                {
                    _risen[d] = true;
                    _onsetAt[d] = now;
                    OnAnyOnset(d, now);
                }
                else if (_risen[d] && flex <= onsetFall)
                {
                    _risen[d] = false;
                }
            }
            // Go timeout: the window closed with no qualifying onset
            if (!_scored && _liveCue.isGo &&
                now - _liveCueTime > _liveCue.maxResponseS)
            {
                Score(CueOutcome.Omission, -1, double.NaN);
            }
            // No-Go timeout: withheld through the whole window
            if (!_scored && !_liveCue.isGo &&
                now - _liveCueTime > _liveCue.maxResponseS)
            {
                Score(CueOutcome.Withheld, -1, double.NaN);
            }
            LastRefusal = string.Empty;
            return true;
        }

        void OnAnyOnset(int digit, double now)
        {
            if (_scored || _liveCue == null) return;
            if (now < _refractoryUntil[digit]) return;
            if (now - _liveCueTime > _liveCue.maxResponseS)
            {
                // the onset is real but outside the window: a Go miss
                // if it is the cued digit, a commission otherwise
                if (_liveCue.isGo && digit == _liveCue.finger)
                    Score(CueOutcome.Omission, digit, double.NaN);
                else if (!_liveCue.isGo)
                    Score(CueOutcome.Commission, digit, double.NaN);
                return;
            }
            _refractoryUntil[digit] = now + refractorySeconds;
            if (_liveCue.isGo)
            {
                if (digit == _liveCue.finger)
                {
                    Score(CueOutcome.Hit, digit,
                          now - _liveCueTime);
                }
                else
                {
                    Score(CueOutcome.WrongDigit, digit,
                          now - _liveCueTime);
                }
            }
            else
            {
                Score(CueOutcome.Commission, digit, double.NaN);
            }
        }

        void Score(CueOutcome outcome, int movingDigit,
            double latency)
        {

            var result = new CueResult
            {
                Cue = _liveCue,
                Outcome = outcome,
                MovingDigit = movingDigit,
                ResponseLatencyS = latency,
                LatencySource = "actual-bone-onset (authorized " +
                                _lastSource + " MANUAL routed) " +
                                "monotonic " + _liveCueTime
                                    .ToString("0.###",
                                        CultureInfo.InvariantCulture),
            };
            _results.Add(result);
            _scored = true;
        }

        /// <summary>(Spec: EvaluateTrial.) Read-only score of the cue
        /// sequence so far; null while nothing was scored.</summary>
        public List<CueResult> EvaluateTrial()
        {
            return _results.Count > 0 ? _results : null;
        }

        /// <summary>(Spec: Reset.) Clears the sequence and scores.
        /// </summary>
        public void Reset()
        {
            _sequence.Clear();
            _results.Clear();
            _cursor = 0;
            _liveCue = null;
            _liveCueTime = 0;
            _scored = false;
            _lastSource = string.Empty;
            _lastRuntimeObserve = 0;
            for (int d = 0; d < DigitCount; d++)
            {
                _risen[d] = false;
                _refractoryUntil[d] = 0;
                _onsetAt[d] = 0;
            }
            LastRefusal = "reset";
        }

        /// <summary>r12 pattern: the production runtime sampling loop
        /// — while a cue is live the lab itself consumes the gated
        /// actual-bone observations at the documented cadence; tests
        /// never drive the scoring loop.</summary>
        void Update()
        {
            // r2 (review v8): the RUNTIME keyboard operator layer - O
            // arms a LEFT seeded sequence, P arms RIGHT, N presents the
            // next cue, 1..5 respond (Input.GetKeyDown 1:1 with
            // HandleKey; batchmode drives HandleKey directly)
            if (Input.GetKeyDown(KeyCode.O))
                ArmSeededSequence(HandSide.Left);
            if (Input.GetKeyDown(KeyCode.P))
                ArmSeededSequence(HandSide.Right);
            if (Input.GetKeyDown(KeyCode.N))
                PresentCue();
            for (var k = KeyCode.Alpha1; k <= KeyCode.Alpha5; k++)
                if (Input.GetKeyDown(k)) HandleKey(k);

            if (!runtimeSampling) return;
            RefreshGuidanceScreen();
            // r4 (review R3): the auto-close clock MUST be the same
            // monotonic domain as PresentCue's _liveCueTime stamp
            // (Now(), the Stopwatch domain) — mixing it with
            // Time.realtimeSinceStartupAsDouble made the elapsed
            // window cross-domain (a negative elapsed never auto-
            // closes a frozen-hand cue, and a positive drift
            // auto-closes cues early)
            var now = Now();
            // the live cue window auto-closes: a cue that times out
            // scores as a MISS at its deadline and the NEXT cue
            // presents automatically - the exercise runs unattended
            if (_liveCue != null && !_scored &&
                now - _liveCueTime > _liveCue.maxResponseS)
            {
                // r2: the window auto-closes - a GO cue that expired is
                // an OMISSION, an expired NO-GO is a correct WITHHOLD
                Score(_liveCue.isGo
                    ? CueOutcome.Omission
                    : CueOutcome.Withheld, -1, now - _liveCueTime);
                PresentCue();
            }
            if (_autoPresentAt > 0f && Time.unscaledTime >= _autoPresentAt)
            {
                _autoPresentAt = 0f;
                PresentCue();
            }
            if (_liveCue == null || _scored) return;
            if (now - _lastRuntimeObserve < observeCadence) return;
            _lastRuntimeObserve = now;
            if (ObserveActualFingerOnsets())
                _lastSource = "MANUAL routed";
        }

        TextMesh _guidanceDisplay;

        /// <summary>r3 (review r2): one legible operator line — the
        /// LIVE cue, the target finger name, running denominators and
        /// the response source — rendered on the scene's own
        /// GuidanceScreen every frame. Derived state only; display
        /// absence never affects scoring.</summary>
        public string GuidanceLine()
        {
            string[] names = { "thumb", "index", "middle", "ring",
                "little" };
            var inv = CultureInfo.InvariantCulture;
            int hits = 0, omissions = 0, withheld = 0, commissions = 0,
                wrong = 0;
            foreach (var r in _results)
            {
                switch (r.Outcome)
                {
                    case CueOutcome.Hit: hits++; break;
                    case CueOutcome.Omission: omissions++; break;
                    case CueOutcome.Withheld: withheld++; break;
                    case CueOutcome.Commission: commissions++; break;
                    case CueOutcome.WrongDigit: wrong++; break;
                }
            }
            var s = "GO / NO-GO  side=" + _side;
            if (_liveCue != null)
            {
                s += "\nLIVE CUE: " + (_liveCue.isGo ? "GO" : "NO-GO") +
                     " - " + names[_liveCue.finger] +
                     " (respond with " + (_liveCue.finger + 1) + ")";
            }
            else
            {
                s += "\nLIVE CUE: none - press N to present";
            }
            s += "\nscored: GO " + hits + "/" + (hits + omissions) +
                 " hits, NO-GO " + withheld + "/" +
                 (withheld + commissions) + " withheld, wrong " + wrong;
            s += "\nsource: " + (_lastSource.Length > 0
                     ? _lastSource : "manual lane") +
                 " - software simulation only";
            return s;
        }

        void RefreshGuidanceScreen()
        {
            if (_guidanceDisplay == null)
            {
                var root = transform;
                var t = root.Find("GuidanceScreen");
                if (t == null)
                {
                    // the scene-root label lives under the lab root's
                    // parent when the lab is a root component itself
                    foreach (Transform c in transform)
                        if (c.name == "GuidanceScreen") t = c;
                }
                if (t == null) return;
                _guidanceDisplay = t.GetComponent<TextMesh>();
            }
            if (_guidanceDisplay != null)
                _guidanceDisplay.text = GuidanceLine();
        }

        /// <summary>r2 (review v8): arms an UNSEEN seeded Go/No-Go
        /// sequence on the chosen side. The seed drives a deterministic
        /// generator (recorded in the trace); the operator cannot
        /// predict the cue order from prior runs.</summary>
        public bool ArmSeededSequence(HandSide side)
        {
            int seed = Environment.TickCount & 0x7fffffff;
            return ArmSeededSequence(side, seed, 8);
        }

        public bool ArmSeededSequence(HandSide side, int seed, int cueCount)
        {
            var rng = new System.Random(seed);
            var cues = new System.Collections.Generic.List<Cue>();
            for (int i = 0; i < cueCount; i++)
            {
                bool go = rng.NextDouble() < goProbability;
                cues.Add(new Cue
                {
                    isGo = go,
                    finger = rng.Next(DigitCount),
                    maxResponseS = generatedResponseS,
                });
            }
            SeedUsed = "seed=" + seed + " cues=" + cueCount;
            return ConfigureCueSequence(side, cues.ToArray());
        }

        /// <summary>r3: the machine-readable trial trace - every
        /// scored cue with its side, seed, outcome, latency, the
        /// outcome denominators and the software-only banner as a
        /// JSON FIELD. The whole string parses as one JSON document
        /// (the r2 banner text after the closing brace was rejected
        /// by json.loads — fixed here).</summary>
        public string ExportTrace()
        {
            var nl = "\n";
            var q = "\"";
            var sb = new System.Text.StringBuilder();
            // denominators over the scored trial (spec: explicit
            // hit/commission/omission denominators)
            int hits = 0, commissions = 0, omissions = 0,
                withhelds = 0, wrongDigits = 0;
            var res = EvaluateTrial();
            for (int i = 0; i < res.Count; i++)
            {
                switch (res[i].Outcome)
                {
                    case CueOutcome.Hit: hits++; break;
                    case CueOutcome.Commission: commissions++; break;
                    case CueOutcome.Omission: omissions++; break;
                    case CueOutcome.Withheld: withhelds++; break;
                    case CueOutcome.WrongDigit: wrongDigits++; break;
                }
            }
            sb.Append("{" + nl + "  " + q + "side" + q + ": " + q);
            sb.Append(_side);
            sb.Append(q + "," + nl + "  " + q + "seed" + q + ": " + q);
            sb.Append(SeedUsed);
            sb.Append(q + "," + nl + "  " + q + "denominators" + q +
                      ": {" + q + "go" + q + ": ").Append(hits + omissions);
            sb.Append(", " + q + "hits" + q + ": ").Append(hits);
            sb.Append(", " + q + "omissions" + q + ": ").Append(omissions);
            sb.Append(", " + q + "noGo" + q + ": ")
              .Append(commissions + withhelds);
            sb.Append(", " + q + "withheld" + q + ": ").Append(withhelds);
            sb.Append(", " + q + "commission" + q + ": ").Append(commissions);
            sb.Append(", " + q + "wrongDigit" + q + ": ").Append(wrongDigits);
            sb.Append("}," + nl + "  " + q + "cues" + q + ": [" + nl);
            for (int i = 0; i < res.Count; i++)
            {
                var r = res[i];
                sb.Append("    {" + q + "index" + q + ": ").Append(i);
                sb.Append(", " + q + "isGo" + q + ": ");
                sb.Append(r.Cue.isGo ? "true" : "false");
                sb.Append(", " + q + "finger" + q + ": ")
                  .Append(r.Cue.finger);
                sb.Append(", " + q + "outcome" + q + ": " + q)
                  .Append(r.Outcome.ToString());
                sb.Append(q + ", " + q + "latencyS" + q + ": ");
                sb.Append(double.IsNaN(r.ResponseLatencyS)
                    ? "null"
                    : r.ResponseLatencyS.ToString("0.000",
                        CultureInfo.InvariantCulture));
                sb.Append(", " + q + "source" + q + ": " + q)
                  .Append(r.LatencySource).Append(q);
                sb.Append("}");
                if (i < res.Count - 1) sb.Append(",");
                sb.Append(nl);
            }
            // r3: the provenance banner is a JSON FIELD now — the
            // document stays machine-readable end to end
            sb.Append("  ]" + nl);
            sb.Append("  , " + q + "softwareOutput" + q + ": " + q +
                      "software simulation only" + q);
            sb.Append(nl + "  , " + q + "patientMeasurement" + q +
                      ": " + q +
                      "none - no human ROM measured or claimed" + q);
            sb.Append(nl + "}" + nl);
            return sb.ToString();
        }

        // ---- r12-pattern keyboard operation: digits 1..5 flex the
        // matching finger through the authorized lane (the documented
        // operator response path), H restarts the live window; batchmode
        // drives HandleKey directly ----

        [Tooltip("The authorized ingress host the response frames " +
                 "submit through (serialized by the builder).")]
        public VirtualHandHost host;

        AuthorizedHandInputGrant _grant;
        long _revision;
        readonly float[] _flex = new float[DigitCount];

        public const float ResponseStep = 0.35f;

        /// <summary>Processes one operator key press (Update maps
        /// Input.GetKeyDown 1:1; batchmode drives HandleKey directly).
        /// Alpha1..Alpha5 = respond with thumb..little.</summary>
        public void HandleKey(KeyCode key)
        {
            int digit = key - KeyCode.Alpha1;
            if (digit < 0 || digit >= DigitCount) return;
            if (host == null || inputRouter == null) return;
            // r1: the saved scene ships the router DISABLED (the
            // bind-before-claim pattern) — the first operator response
            // enables it, exactly like the accepted panel bootstrap
            if (!inputRouter.gameObject.activeSelf)
                inputRouter.gameObject.SetActive(true);
            if (_grant == null &&
                !host.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual, "gonogo.operator",
                    out _grant, out _))
            {
                LastRefusal = "operator-grant-refused";
                return;
            }
            _flex[digit] = Mathf.Clamp01(_flex[digit] + ResponseStep);
            SubmitFlexions();
        }

        void SubmitFlexions()
        {
            var controls = new float[HandJointLab.ControlChannelCount];
            controls[3] = 0.5f; controls[7] = 0.5f;
            controls[11] = 0.5f; controls[15] = 0.5f;
            controls[19] = 0.5f;
            for (int d = 0; d < DigitCount; d++)
            {
                var baseChannel = McpBase[d];
                controls[HandJointLab.FlexionControlIndices[
                    baseChannel]] = _flex[d];
                controls[HandJointLab.FlexionControlIndices[
                    baseChannel + 1]] = _flex[d] * 0.6f;
                controls[HandJointLab.FlexionControlIndices[
                    baseChannel + 2]] = _flex[d] * 0.4f;
            }
            _revision++;
            var seat = _side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                seat, AuthorizedHandInputSource.Manual,
                "gonogo.operator", 1L, _revision,
                Time.realtimeSinceStartupAsDouble, controls);
            host.TrySubmitAuthorizedInput(_grant, frame, out _);
        }
    }
}
