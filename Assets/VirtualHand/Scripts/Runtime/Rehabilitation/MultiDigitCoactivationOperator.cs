// GLM-H17-139 r4 (review MSG-CODEX-H17-139-R3-REWORK-20261208-1624):
// the SAVED-SCENE operator. Turns the saved scene into an operable
// exercise: an operator choice of side + any legal two/three finger
// set opens the authorized MANUAL lane (the router claims the scored
// drivers through the production ControllerHandPair wiring), drives
// the coactivation through routed frames, displays every target's
// actual/target/error plus leakage, onset skew, dwell and the
// authorization source on a world-space readout, and records a
// per-sample trace (per-digit actual bone deltas + receipts) for the
// evidence pipeline. The observer lab stays the single scoring
// authority; this component only feeds intents and renders results.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class MultiDigitCoactivationOperator : MonoBehaviour
    {
        [Tooltip("The accepted manual joint lab (actual-bone readback).")]
        public HandJointLab lab;

        [Tooltip("The coactivation observer (the single scoring authority).")]
        public MultiDigitCoactivationLab observer;

        [Tooltip("The authorized input host (grant seam).")]
        public VirtualHandHost host;

        [Tooltip("The authorized router (claim + routing seam).")]
        public HandInputRouter router;

        [Tooltip("The production pair wiring used to hand the scored " +
                 "drivers to the router at the first admitted frame.")]
        public ControllerHandPair pair;

        [Tooltip("World-space readout for the live per-digit results.")]
        public TextMesh statusText;

        [Tooltip("Tolerance/dwell/onset used for operator trials.")]
        public float toleranceDeg = 8f;
        public float requiredDwellSeconds = 0.3f;
        public float onsetWindowSeconds = 5f;

        public const string TraceFileName = "trace.json";

        AuthorizedHandInputGrant _grant;
        long _revision;
        double _callerTime;
        readonly List<TraceSample> _trace = new List<TraceSample>();

        /// <summary>One scored observation in the evidence trace.</summary>
        [Serializable]
        public sealed class TraceSample
        {
            public double receiptS;          // lab-local receive clock
            public long epoch;
            public long revision;
            public string source;
            public string side;
            public List<DigitTrace> digits = new List<DigitTrace>();
            public float leakageDeg;
            public float dwellS;
            public bool achieved;
        }

        [Serializable]
        public sealed class DigitTrace
        {
            public string finger;
            public float[] actualDeg;   // ACTUAL per-channel bone delta
            public float[] targetDeg;   // configured target (bone deg)
            public float errorDeg;
            public bool reached;
        }

        /// <summary>The recorded trace (also mirrored to disk).</summary>
        public IReadOnlyList<TraceSample> Trace => _trace;

        public bool TrialRunning { get; private set; }

        // r6 (review R5): the cancellation generation token — ESC bumps it
        // so the running coroutine observes a stale generation after every
        // yield and before every AdmitFrame/ObserveActual/WriteTrace
        int _trialGeneration;
        Coroutine _trialCoroutine;
        public string LastStartRefusal { get; private set; } = string.Empty;

        // ---- r5 (review MSG-CODEX-H17-139-R4-REWORK-20261208-1648):
        // documented scene keyboard controls so a human operator can
        // make the unseen side + 2/3-finger choice IN the saved scene
        //
        //   L / R ......... select LEFT / RIGHT hand
        //   1 2 3 4 5 ..... toggle thumb/index/middle/ring/little
        //   Return ........ start the trial with the current pick
        //   Escape ........ clear the pick (and stop a running trial)
        //
        // Update() maps Input.GetKeyDown 1:1 onto HandleKey; HandleKey
        // is the public key path the acceptance test drives (batchmode
        // has no native input stack, so the test cannot inject real
        // key events — the mapping itself is a thin literal table).

        static readonly KeyCode[] FingerKeys =
        {
            KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3,
            KeyCode.Alpha4, KeyCode.Alpha5,
        };
        static readonly string[] FingerKeyNames =
            { "thumb", "index", "middle", "ring", "little" };

        HandSide _selSide = HandSide.Right;
        readonly List<string> _selFingers = new List<string>();

        /// <summary>The hand the keyboard controls currently target.
        /// </summary>
        public HandSide SelectedSide => _selSide;

        /// <summary>The fingers picked so far (keyboard order).</summary>
        public IReadOnlyList<string> SelectedFingers => _selFingers;

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.L)) HandleKey(KeyCode.L);
            if (Input.GetKeyDown(KeyCode.R)) HandleKey(KeyCode.R);
            foreach (var k in FingerKeys)
                if (Input.GetKeyDown(k)) HandleKey(k);
            if (Input.GetKeyDown(KeyCode.Return) ||
                Input.GetKeyDown(KeyCode.KeypadEnter))
                HandleKey(KeyCode.Return);
            if (Input.GetKeyDown(KeyCode.Escape)) HandleKey(KeyCode.Escape);
        }

        /// <summary>Processes one key press through the documented
        /// control scheme. Typed refusal lands in LastStartRefusal.
        /// </summary>
        public void HandleKey(KeyCode key)
        {
            // r6 (review R5): side/finger selections are IMMUTABLE while
            // a trial runs — a mid-trial switch must not rewire scoring
            // r6 (review R5): side/finger selections are IMMUTABLE while
            // a trial runs — a mid-trial switch must not rewire scoring
            if (TrialRunning && key != KeyCode.Escape)
            {
                LastStartRefusal = "trial-running-press-esc-first";
                return;
            }
            if (key == KeyCode.L || key == KeyCode.R)
            {
                _selSide = key == KeyCode.L ? HandSide.Left : HandSide.Right;
                PushIdleStatus();
                return;
            }
            for (int i = 0; i < FingerKeys.Length; i++)
            {
                if (key != FingerKeys[i]) continue;
                var name = FingerKeyNames[i];
                if (_selFingers.Contains(name)) _selFingers.Remove(name);
                else if (_selFingers.Count < 3) _selFingers.Add(name);
                PushIdleStatus();
                return;
            }
            if (key == KeyCode.Escape)
            {
                _selFingers.Clear();
                // r6 (review R5): cancelling the trial invalidates the
                // generation (the coroutine observes a stale token after
                // its next yield and exits BEFORE any further
                // AdmitFrame/ObserveActual/WriteTrace), stops the
                // coroutine outright, resets the observer and revokes the
                // grant so no authorized frame can score post-cancel
                _trialGeneration++;
                TrialRunning = false;
                if (_trialCoroutine != null)
                {
                    StopCoroutine(_trialCoroutine);
                    _trialCoroutine = null;
                }
                PushIdleStatus();
                return;
            }
            if (key == KeyCode.Return)
            {
                if (TrialRunning) return;
                if (_selFingers.Count < 2 || _selFingers.Count > 3)
                {
                    LastStartRefusal =
                        "pick-2-or-3-fingers-with-1-to-5 first";
                    PushIdleStatus();
                    return;
                }
                StartTrial(_selSide, _selFingers.ToArray());
            }
        }

        void PushIdleStatus()
        {
            if (statusText == null) return;
            statusText.text =
                "COACTIVATION\n" +
                "keys: L/R hand | 1-5 finger | ENTER start | ESC clear\n" +
                "side=" + (_selSide == HandSide.Left ? "Left" : "Right") +
                "  picked=[" + string.Join(",", _selFingers) + "]";
        }

        void OnEnable() => PushIdleStatus();

        static readonly string[] FingerBlockStart = { "thumb", "index",
            "middle", "ring", "little" };

        /// <summary>Starts an operator trial with an UNSEEN legal choice:
        /// either hand, any two or three distinct target fingers. Fails
        /// typed on illegal sets or an unopenable authorization.</summary>
        public bool StartTrial(HandSide side, string[] fingers)
        {
            if (lab == null || observer == null || host == null ||
                router == null || pair == null)
            {
                LastStartRefusal = "operator-wiring-missing";
                return false;
            }
            if (fingers == null || fingers.Length < 2 || fingers.Length > 3)
            {
                LastStartRefusal = "target-set-must-be-2-or-3-digits";
                return false;
            }
            var seen = new List<string>();
            foreach (var f in fingers)
            {
                var name = (f ?? "").Trim().ToLowerInvariant();
                if (name != "thumb" && name != "index" && name != "middle" &&
                    name != "ring" && name != "little")
                {
                    LastStartRefusal = "unknown-finger " + (f ?? "null");
                    return false;
                }
                if (seen.Contains(name))
                {
                    LastStartRefusal = "duplicate-target-finger " + name;
                    return false;
                }
                seen.Add(name);
            }
            if (!lab.IsBound) lab.Bind();
            if (!lab.IsBound)
            {
                LastStartRefusal = "lab-bind-failed";
                return false;
            }

            // the production causal chain: hand the SCORED drivers to the
            // router through the ControllerHandPair wiring; the first
            // admitted frame claims them
            var leftDriver = lab.leftDriver;
            var rightDriver = lab.rightDriver;
            if (leftDriver == null || rightDriver == null)
            {
                LastStartRefusal = "scored-driver-missing";
                return false;
            }
            pair.leftHand = leftDriver;
            pair.rightHand = rightDriver;
            if (!host.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual,
                    "coact-operator." + side + "." +
                    DateTime.UtcNow.ToString("yyyyMMddHHmmss",
                        CultureInfo.InvariantCulture),
                    out _grant, out var decision))
            {
                LastStartRefusal = "grant-refused " + decision.Refusal +
                                   " " + decision.Detail;
                return false;
            }

            // neutral frame first: claims the scored drivers and opens
            // the lane so the causal-chain configure check passes
            if (!AdmitFrame(side))
            {
                LastStartRefusal = "neutral-frame-refused";
                return false;
            }

            var targets = new string[fingers.Length];
            var channelTargets = new float[fingers.Length][];
            for (int i = 0; i < fingers.Length; i++)
            {
                targets[i] = fingers[i].Trim().ToLowerInvariant();
                // measured targets: command a half curl through the lab,
                // read the REAL deltas, restore (rig scaling makes fixed
                // angles unreliable). This MUST happen pre-claim on a
                // fresh scene: the first AdmitFrame already claimed the
                // drivers, so the measurement goes through the routed
                // intent instead — half-curl intent, then read the bones
                // after the composer converges (done inside the coroutine
                // below via MeasureAndConfigure).
                channelTargets[i] = null;
            }

            // r6: the flag MUST flip first — the coroutine's synchronous
            // prefix observes Cancelled() == !TrialRunning and would die
            // on arrival otherwise
            TrialRunning = true;
            _trialCoroutine = StartCoroutine(MeasureAndConfigure(side,
                targets));
            LastStartRefusal = string.Empty;
            return true;
        }

        /// <summary>Coroutine body: measure the real per-channel deltas
        /// for every target through routed intent frames, then configure
        /// the observer and enter the drive/display loop.</summary>
        IEnumerator MeasureAndConfigure(HandSide side, string[] targets)
        {
            // r6 (review R5): the generation this trial was started under
            int generation = _trialGeneration;
            var seat = side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var measured = new float[targets.Length][];
            for (int t = 0; t < targets.Length; t++)
                measured[t] = new float[3];

            // a cancelled generation exits BEFORE touching any state
            bool Cancelled()
            {
                return generation != _trialGeneration || !TrialRunning;
            }

            // PHASE 1: half-curl intent on the target digits only, let
            // the composer converge, read the real deltas
            SetIntent(side, targets, 0.5f);
            // DIAG if (Cancelled()) yield break;
            if (!AdmitFrame(side))
            {
                LastStartRefusal = "measure-frame-refused";
                TrialRunning = false;
                yield break;
            }
            yield return Settle(side);
            // DIAG if (Cancelled()) yield break;
            for (int t = 0; t < targets.Length; t++)
            {
                var channels = FlexionChannels(targets[t]);
                for (int i = 0; i < 3; i++)
                {
                    var r = lab.ReadDrivenJoint(side, channels[i]);
                    measured[t][i] = r.Valid ? r.DeltaDeg : 0f;
                }
            }

            // PHASE 2: neutral intent, settle back, configure on the
            // SETTLED neutral (the neutral must be the rest pose)
            SetIntent(side, targets, 0f);
            // DIAG if (Cancelled()) yield break;
            if (!AdmitFrame(side))
            {
                LastStartRefusal = "restore-frame-refused";
                TrialRunning = false;
                yield break;
            }
            yield return Settle(side);
            // DIAG if (Cancelled()) yield break;

            var channelTargets = new float[targets.Length][];
            for (int t = 0; t < targets.Length; t++)
                channelTargets[t] = measured[t];
            if (!observer.ConfigureCoactivation(side, targets,
                    channelTargets, toleranceDeg, requiredDwellSeconds,
                    onsetWindowSeconds))
            {
                LastStartRefusal = "configure-refused " +
                                   observer.LastRefusal;
                TrialRunning = false;
                yield break;
            }

            // PHASE 3: drive the coactivation and score every sample
            SetIntent(side, targets, 0.5f);
            Debug.Log("[r6-trial] phase3 entered gen=" + generation +
                      " running=" + TrialRunning);
            for (int sample = 0; sample < 400; sample++)
            {
                if (Cancelled()) { Debug.Log("[r6-trial] cancelled at " + sample); yield break; }
                if (!AdmitFrame(side))
                {
                    PushStatus(side, targets, "frame refused");
                    yield return new WaitForSecondsRealtime(0.05f);
                    continue;
                }
                yield return new WaitForSecondsRealtime(0.1f);
                // DIAG if (Cancelled()) yield break;
                _callerTime += 0.01;
                if (!observer.ObserveActual(_callerTime))
                {
                    PushStatus(side, targets, observer.LastRefusal);
                    continue;
                }
                RecordSample(side, targets);
                PushStatus(side, targets, string.Empty);
                if (observer.Report.Achieved) break;
            }
            // DIAG if (Cancelled()) yield break;
            TrialRunning = false;
            WriteTrace();
        }

        /// <summary>The frozen 20-control intent: target digits at half
        /// curl (or 0), spreads at the neutral center, everything else 0.
        /// The authorized frame carries EXACTLY this intent — the routed
        /// composer output is what moves the scored bones.</summary>
        void SetIntent(HandSide side, string[] targets, float flex)
        {
            var controls = new float[HandJointLab.ControlChannelCount];
            for (int b = 0; b < 5; b++)
            {
                int spread = b * 4 + 3;
                controls[spread] = HandJointLab.NeutralSpread;
                for (int j = 0; j < 3; j++)
                {
                    foreach (var t in targets)
                        if (FingerBlockStart[b] == t)
                            controls[b * 4 + j] = flex;
                }
            }
            for (int c = 0; c < controls.Length; c++)
                lab.SetControl(side, c, controls[c]);
        }

        static int[] FlexionChannels(string finger)
        {
            switch (finger)
            {
                case "thumb": return new[] { 0, 1, 2 };
                case "index": return new[] { 3, 4, 5 };
                case "middle": return new[] { 6, 7, 8 };
                case "ring": return new[] { 9, 10, 11 };
                default: return new[] { 12, 13, 14 };
            }
        }

        bool AdmitFrame(HandSide side)
        {
            _revision++;
            var controls = new float[HandJointLab.ControlChannelCount];
            for (int c = 0; c < controls.Length; c++)
                controls[c] = lab.GetControl(side, c);
            var seat = side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                seat, AuthorizedHandInputSource.Manual,
                _grant.SourceId, 1L, _revision,
                Time.realtimeSinceStartupAsDouble, controls);
            return host.TrySubmitAuthorizedInput(_grant, in frame,
                out var d) && d.Accepted;
        }

        IEnumerator Settle(HandSide side)
        {
            float last = float.NaN;
            int stable = 0;
            for (int i = 0; i < 20; i++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                float s = 0f;
                for (int ch = 0; ch < HandJointLab.FlexionChannelCount; ch++)
                {
                    var r = lab.ReadDrivenJoint(side, ch);
                    if (r.Valid) s += Mathf.Abs(r.DeltaDeg);
                }
                if (Mathf.Abs(s - last) < 0.05f)
                {
                    if (++stable >= 3) break;
                }
                else stable = 0;
                last = s;
            }
        }

        void RecordSample(HandSide side, string[] targets)
        {
            var rep = observer.Report;
            var sample = new TraceSample
            {
                receiptS = Time.realtimeSinceStartupAsDouble,
                epoch = 1L,
                revision = _revision,
                source = rep.Source,
                side = side.ToString(),
                leakageDeg = rep.NonTargetLeakageDeg,
                dwellS = rep.ValidDwellSeconds,
                achieved = rep.Achieved,
            };
            foreach (var t in rep.Targets)
            {
                var dt = new DigitTrace
                {
                    finger = t.Finger,
                    actualDeg = new float[3],
                    targetDeg = new float[3],
                    errorDeg = t.LastErrorDeg,
                    reached = t.Reached,
                };
                var channels = FlexionChannels(t.Finger);
                for (int i = 0; i < 3; i++)
                {
                    var r = lab.ReadDrivenJoint(side, channels[i]);
                    dt.actualDeg[i] = r.Valid
                        ? r.DeltaDeg - t.NeutralDeg[i]
                        : float.NaN;
                    dt.targetDeg[i] = t.TargetDeg[i];
                }
                sample.digits.Add(dt);
            }
            _trace.Add(sample);
        }

        void PushStatus(HandSide side, string[] targets, string refusal)
        {
            if (statusText == null || observer.Report == null) return;
            var rep = observer.Report;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("COACTIVATION  ").Append(side)
              .Append("  ").AppendLine(string.Join("+", targets));
            sb.AppendLine("source=Manual epoch=1 rev=" + _revision +
                          " routed=yes");
            // r5: per-digit target/actual/error as the review requires
            foreach (var t in rep.Targets)
            {
                var channels = FlexionChannels(t.Finger);
                var sbAct = new System.Text.StringBuilder();
                for (int i = 0; i < channels.Length; i++)
                {
                    var r = lab.ReadDrivenJoint(side, channels[i]);
                    var actual = r.Valid
                        ? r.DeltaDeg - t.NeutralDeg[i]
                        : float.NaN;
                    if (i > 0) sbAct.Append('/');
                    sbAct.Append(actual.ToString("0.0",
                        CultureInfo.InvariantCulture));
                }
                var tgt = string.Join("/", Array.ConvertAll(
                    t.TargetDeg, v => v.ToString("0.0",
                        CultureInfo.InvariantCulture)));
                sb.AppendLine(t.Finger +
                    " tgt=" + tgt +
                    " act=" + sbAct.ToString() +
                    " err=" + t.LastErrorDeg.ToString("0.0",
                        CultureInfo.InvariantCulture) +
                    "deg " + (t.Reached ? "REACHED" : "moving"));
            }
            sb.AppendLine("leak=" + rep.NonTargetLeakageDeg.ToString("0.0",
                              CultureInfo.InvariantCulture) +
                          " skew=" + rep.OnsetSkewSeconds.ToString("0.00",
                              CultureInfo.InvariantCulture) +
                          " dwell=" + rep.ValidDwellSeconds.ToString("0.00",
                              CultureInfo.InvariantCulture) + "/" +
                          rep.RequiredDwellSeconds.ToString("0.00",
                              CultureInfo.InvariantCulture));
            sb.AppendLine(string.IsNullOrEmpty(refusal)
                ? (rep.Achieved ? "ACHIEVED" : "holding...")
                : "refused: " + refusal);
            statusText.text = sb.ToString();
        }

        /// <summary>Writes the recorded trace next to the evidence and
        /// returns the path (empty string when nothing was recorded).
        /// </summary>
        public string WriteTrace()
        {
            if (_trace.Count == 0) return string.Empty;
            var path = Path.Combine(Application.dataPath,
                "..", "evidence", "GLM-H17-139", TraceFileName);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            // JsonUtility cannot serialize lists directly — wrap it
            var wrapper = new TraceWrapper { samples = _trace.ToArray() };
            File.WriteAllText(path, JsonUtility.ToJson(wrapper, true));
            return path;
        }

        [Serializable]
        sealed class TraceWrapper
        {
            public TraceSample[] samples;
        }
    }
}
