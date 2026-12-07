// GLM-H06-125: the wrist-finger DECOUPLING exercise. The user holds an
// arbitrary (unseen) finger posture while driving continuous wrist
// FE/RU/PS motion through the ACCEPTED anatomical route; the lab measures
// on the ACTUAL Elena bones whether the finger posture stays stable:
//
//   CaptureFingerBaseline - freeze the user-defined start posture: the
//                           local rotations of every finger bone on the
//                           side, plus the wrist-bone rest for the
//                           wrist-progress read
//   SampleActualPose      - read the ACTUAL local-bone finger angles and
//                           wrist/forearm pose on the same frames
//   EvaluateStability     - per dt step during wrist motion: max finger
//                           drift vs baseline (max joint distance in the
//                           local frame), wrist progress from the
//                           rest-relative wrist rotation — recorded
//                           SEPARATELY; a wrist command with an unchanged
//                           actual rig cannot count as completed motion
//   ResetSide             - clear baseline, samples and metrics
//
// Honesty contract (spec v1):
//   - everything measured lives on the actual Elena bones (local frames);
//     an input echo (command admitted, rig unchanged) is NOT motion and
//     never completes the exercise;
//   - unavailable bones refuse with a typed reason;
//   - the opposite hand and the finger controls are never written by
//     this lab (structural preservation; no channel writer exists);
//   - forearm PS is labelled PS, never folded into a wrist angle;
//   - provenance stays MANUAL software command.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.H06;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy
{
    public sealed class WristFingerDecouplingLab : MonoBehaviour
    {
        [Tooltip("The accepted anatomical lab whose accepted route the " +
                 "user drives (sole authorized write path).")]
        public AnatomicalWristLabController anatomicalLab;

        [Tooltip("Completion requires at least this much actual wrist " +
                 "rotation from rest (degrees, rest-relative).")]
        public double wristProgressGoalDeg = 15.0;

        [Tooltip("Finger posture drift above this (degrees, max joint " +
                 "local-frame distance) breaks stability.")]
        public double stabilityBandDeg = 5.0;

        public const string StateIdle = "idle";
        public const string StateReady = "ready";
        public const string StateComplete = "complete";

        sealed class SideState
        {
            // finger-bone local rotations at the user's start posture
            public Dictionary<string, Quaternion> Baseline =
                new Dictionary<string, Quaternion>();
            public bool HasBaseline;

            // wrist progress read
            public Quaternion WristRest = Quaternion.identity;
            public bool HasWristRest;
            public double MaxWristProgressDeg;
            public double MaxFingerDriftDeg = -1.0; // <0 = not yet measured
            public int Samples;
            public string LastRefusal = "none";
            public string State = "idle";
            // r3 (review hour2015): per-frame auto-evaluation while the
            // trial is active - drift spikes BETWEEN key presses must be
            // caught, so the E key can no longer be the only sampler
            public bool AutoEvaluated;
            public string AutoRefusal = "none";
            public bool AutoCompleted;
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        SeatedHandSide _nextSide = SeatedHandSide.Right;

        SideState Side(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left : _right;

        public void SetNextSide(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left || side == SeatedHandSide.Right)
                _nextSide = side;
        }

        public SeatedHandSide NextSide => _nextSide;

        /// <summary>The finger bones observed for a side (the driver's
        /// native rig hierarchy, resolved via the accepted lab).</summary>
        Transform[] FingerBones(SeatedHandSide side)
        {
            var driver = anatomicalLab != null
                ? anatomicalLab.SideDriver(side) : null;
            if (driver == null) return null;
            var bones = driver.GetComponentsInChildren<Transform>(true);
            var picked = new List<Transform>();
            foreach (var t in bones)
            {
                // the native rig's phalange segments: index/middle/ring/
                // little + thumb chains carry "_0" suffixed segments; the
                // wrist/palm anchors are excluded by name
                if (t.name.StartsWith("hand.", StringComparison.Ordinal))
                    continue;
                if (t.name.StartsWith("thumb", StringComparison.Ordinal) ||
                    t.name.StartsWith("index", StringComparison.Ordinal) ||
                    t.name.StartsWith("middle", StringComparison.Ordinal) ||
                    t.name.StartsWith("ring", StringComparison.Ordinal) ||
                    t.name.StartsWith("pinky", StringComparison.Ordinal))
                    picked.Add(t);
            }
            return picked.ToArray();
        }

        /// <summary>(Spec function: CaptureFingerBaseline.) Freezes the
        /// CURRENT side's actual finger-bone local rotations and the
        /// wrist-bone rest as the user-defined start posture. Unavailable
        /// bones refuse with a typed reason.</summary>
        public bool CaptureFingerBaseline()
        {
            var s = Side(_nextSide);
            if (anatomicalLab == null)
            {
                s.LastRefusal = "anatomical-lab-missing";
                return false;
            }
            var bones = FingerBones(_nextSide);
            if (bones == null || bones.Length == 0)
            {
                s.LastRefusal = "finger-bones-missing";
                return false;
            }
            var wrist = anatomicalLab.ResolveRigWrist(_nextSide);
            if (wrist == null)
            {
                s.LastRefusal = "wrist-bone-missing";
                return false;
            }
            s.Baseline.Clear();
            foreach (var b in bones)
                s.Baseline[b.name] = b.localRotation;
            s.HasBaseline = true;
            s.WristRest = wrist.rotation;
            s.HasWristRest = true;
            s.MaxWristProgressDeg = 0;
            s.MaxFingerDriftDeg = -1;
            s.Samples = 0;
            s.LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: SampleActualPose.) Reads the ACTUAL
        /// pose of the CURRENT side: max finger drift vs the baseline
        /// (max joint local-frame angle distance) and the wrist progress
        /// (rest-relative wrist-bone rotation). Returns false with a
        /// typed refusal when the bones disappeared mid-exercise.</summary>
        public bool SampleActualPose(out double fingerDriftDeg,
            out double wristProgressDeg, out string refusal)
        {
            var s = Side(_nextSide);
            fingerDriftDeg = -1;
            wristProgressDeg = -1;
            if (!s.HasBaseline)
            {
                refusal = "no-baseline";
                s.LastRefusal = refusal;
                return false;
            }
            var bones = FingerBones(_nextSide);
            if (bones == null || bones.Length == 0)
            {
                refusal = "finger-bones-missing";
                s.LastRefusal = refusal;
                return false;
            }
            var wrist = anatomicalLab != null
                ? anatomicalLab.ResolveRigWrist(_nextSide) : null;
            if (wrist == null)
            {
                refusal = "wrist-bone-missing";
                s.LastRefusal = refusal;
                return false;
            }
            // finger drift: max joint distance in each bone's LOCAL
            // frame. r2 (review hour1915): a bone WITHOUT a baseline
            // entry is a rig mismatch - REFUSE instead of silently
            // skipping it (a skipped bone would under-report drift).
            double max = 0;
            foreach (var b in bones)
            {
                if (!s.Baseline.TryGetValue(b.name,
                        out var rest))
                {
                    refusal = "baseline-bone-mismatch";
                    s.LastRefusal = refusal;
                    return false;
                }
                var d = Quaternion.Angle(rest, b.localRotation);
                if (d > max) max = d;
            }
            fingerDriftDeg = max;
            // wrist progress: rest-relative world-rotation angle of the
            // wrist bone (its world orientation is what the exercise
            // changes; the local frame belongs to the finger chains)
            wristProgressDeg = Quaternion.Angle(
                s.WristRest, wrist.rotation);
            refusal = "none";
            s.MaxFingerDriftDeg = s.MaxFingerDriftDeg < 0
                ? max : Math.Max(s.MaxFingerDriftDeg, max);
            s.MaxWristProgressDeg = Math.Max(s.MaxWristProgressDeg,
                wristProgressDeg);
            s.Samples++;
            return true;
        }

        /// <summary>r4 (review hour2045): config validation gate —
        /// NaN/non-finite/out-of-range public config must refuse the
        /// evaluation BEFORE any scoring happens: a NaN stability band
        /// makes every drift comparison false (completion despite
        /// drift) and a negative goal completes instantly. Returns an
        /// error string or null when the config is usable.</summary>
        public string ConfigError()
        {
            if (double.IsNaN(stabilityBandDeg) ||
                double.IsInfinity(stabilityBandDeg) ||
                stabilityBandDeg <= 0)
                return "invalid-stability-band";
            if (double.IsNaN(wristProgressGoalDeg) ||
                double.IsInfinity(wristProgressGoalDeg) ||
                wristProgressGoalDeg < 0)
                return "invalid-progress-goal";
            return null;
        }

        /// <summary>(Spec function: EvaluateStability.) One evaluation
        /// step on the CURRENT side. A step counts as wrist motion only
        /// when the ACTUAL wrist bone moved (progress grows); the finger
        /// posture must stay inside the stability band. The exercise
        /// completes when the goal wrist progress was reached with
        /// stability intact. A wrist command whose actual rig never
        /// moved cannot complete — the progress read lives on the
        /// bone.</summary>
        public bool EvaluateStability(double dt, out string refusal)
        {
            if (!IsFinite(dt) || dt <= 0)
            {
                refusal = "invalid-dt";
                Side(_nextSide).LastRefusal = refusal;
                return false;
            }
            // r4 (review hour2045): config validation BEFORE any scoring
            // — a NaN stability band makes every drift comparison false
            // (completion despite drift) and a negative goal completes
            // instantly; refuse with no state change
            var configError = ConfigError();
            if (configError != null)
            {
                refusal = configError;
                Side(_nextSide).LastRefusal = refusal;
                return false;
            }
            var s = Side(_nextSide);
            if (s.State == "complete")
            {
                // r2 (review hour1915): no duplicate completions - the
                // finished trial stays finished until ResetSide
                refusal = "already-complete";
                s.LastRefusal = refusal;
                return false;
            }
            if (!SampleActualPose(out var drift, out var progress,
                    out refusal))
            {
                return false;
            }
            if (progress < 1e-6 && s.MaxWristProgressDeg < 1e-6)
            {
                // the actual rig has not moved at all: the accepted
                // command echo must not be mistaken for motion
                refusal = "no-actual-wrist-motion";
                s.LastRefusal = refusal;
                return false;
            }
            // r2 (review hour1915): stability is judged on the WHOLE
            // trial peak (MaxFingerDriftDeg), not the current sample - a
            // posture that drifted far and later recovered has still
            // violated the "stable while wrist moves" contract
            if (s.MaxFingerDriftDeg >= 0 &&
                s.MaxFingerDriftDeg > stabilityBandDeg)
            {
                refusal = "finger-posture-unstable";
                s.LastRefusal = refusal;
                return false;
            }
            if (s.MaxWristProgressDeg >= wristProgressGoalDeg)
            {
                s.State = "complete";
                s.LastRefusal = "none";
                refusal = "none";
                return true;
            }
            refusal = "none";
            s.LastRefusal = "none";
            return false;
        }

        public string State(SeatedHandSide side) =>
            Side(side).HasBaseline
                ? (Side(side).State == "complete"
                    ? StateComplete : StateReady)
                : StateIdle;

        /// <summary>Max finger drift measured on the side (degrees;
        /// -1 = not yet measured).</summary>
        public double MaxFingerDriftDeg(SeatedHandSide side) =>
            Side(side).MaxFingerDriftDeg;

        /// <summary>Max actual wrist progress measured on the side
        /// (degrees from rest).</summary>
        public double MaxWristProgressDeg(SeatedHandSide side) =>
            Side(side).MaxWristProgressDeg;

        public int Samples(SeatedHandSide side) => Side(side).Samples;

        /// <summary>r2: number of completed trials on the side (for the
        /// no-duplicate-completion counterexample).</summary>
        public int Completions(SeatedHandSide side) =>
            Side(side).State == "complete" ? 1 : 0;

        /// <summary>r3: whether the per-frame auto-evaluation ran for the
        /// side while its trial was active.</summary>
        public bool AutoEvaluated(SeatedHandSide side) =>
            Side(side).AutoEvaluated;

        /// <summary>r3: the last auto-evaluation refusal (per frame).</summary>
        public string AutoRefusal(SeatedHandSide side) =>
            Side(side).AutoRefusal;

        /// <summary>(Spec function: ResetSide.) Clears the side's
        /// baseline, samples and metrics. The opposite side is untouched
        /// (spec: opposite hand stays unchanged unless operated).</summary>
        public void ResetSide(SeatedHandSide side)
        {
            var s = Side(side);
            s.Baseline.Clear();
            s.HasBaseline = false;
            s.HasWristRest = false;
            s.MaxWristProgressDeg = 0;
            s.MaxFingerDriftDeg = -1;
            s.Samples = 0;
            s.LastRefusal = "none";
            s.State = "idle";
        }

        /// <summary>Operator channel for the saved scene: B captures the
        /// baseline on the CURRENT side, E evaluates one step, R resets
        /// the CURRENT side. The wrist motion itself happens only through
        /// the accepted anatomical controls.</summary>
        public bool HandleOperatorKey(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.B: return CaptureFingerBaseline();
                case KeyCode.E: return EvaluateStability(0.1, out _);
                case KeyCode.R: ResetSide(_nextSide); return true;
                default: return false;
            }
        }

        /// <summary>Readable status: baseline, max wrist progress and max
        /// finger drift, side-labelled; PS labelled as its own channel.</summary>
        public string DecouplingStatus()
        {
            return "wrist-finger decoupling (actual bone read; MANUAL " +
                   "route)\n" + StatusSide(SeatedHandSide.Left) + "\n" +
                   StatusSide(SeatedHandSide.Right);
        }

        string StatusSide(SeatedHandSide side)
        {
            var s = Side(side);
            // short lines: the world-space display must stay readable
            // in the capture framing (review hour2015: no clipped text)
            return string.Format(CultureInfo.InvariantCulture,
                "{0}{1}: state={2} baseline={3}\n" +
                "  wristProgressMax={4:F2}d\n" +
                "  fingerDriftMax={5:F2}d samples={6}\n" +
                "  refusal={7} (FE/RU/PS + finger posture; PS labelled " +
                "PS)",
                side, side == _nextSide ? "*" : "", s.State,
                s.HasBaseline, s.MaxWristProgressDeg,
                s.MaxFingerDriftDeg, s.Samples, s.LastRefusal);
        }

        TextMesh _display;

        /// <summary>Operator keys for the saved scene; display refreshes
        /// every frame.</summary>
        void Update()
        {
            if (_display == null)
            {
                var root = GameObject.Find(
                    AnatomicalWristLabController.RootName);
                if (root == null) return;
                var t = root.transform.Find("DecouplingDisplay");
                if (t == null) return;
                _display = t.GetComponent<TextMesh>();
                if (_display == null) return;
            }
            if (Input.GetKeyDown(KeyCode.B)) HandleOperatorKey(KeyCode.B);
            if (Input.GetKeyDown(KeyCode.E)) HandleOperatorKey(KeyCode.E);
            if (Input.GetKeyDown(KeyCode.R)) HandleOperatorKey(KeyCode.R);
            // r3 (review hour2015): while a trial is active, EVERY frame
            // samples the actual bones - drift spikes between key presses
            // can no longer be missed. The per-frame pass only RECORDS
            // the drift peak and wrist progress (SampleActualPose);
            // completion verdicts stay on the explicit EvaluateStability
            // calls so the operator's E key keeps its semantics.
            foreach (var side in new[] { SeatedHandSide.Left,
                SeatedHandSide.Right })
            {
                var s = Side(side);
                if (!s.HasBaseline || s.State == "complete")
                    continue;
                // r4: the per-frame recorder honours the same config
                // gate — a NaN band must not silently report "none"
                var configError = ConfigError();
                if (configError != null)
                {
                    s.AutoEvaluated = true;
                    s.AutoRefusal = configError;
                    continue;
                }
                var savedNext = _nextSide;
                _nextSide = side;
                if (SampleActualPose(out var drift, out var progress,
                        out var sampleRefusal))
                {
                    s.AutoEvaluated = true;
                    s.AutoRefusal = drift > stabilityBandDeg
                        ? "finger-posture-unstable" : "none";
                }
                else
                {
                    s.AutoEvaluated = true;
                    s.AutoRefusal = sampleRefusal;
                }
                _nextSide = savedNext;
            }
            _display.text = DecouplingStatus();
        }

        static bool IsFinite(double d) =>
            !double.IsNaN(d) && !double.IsInfinity(d);
    }
}