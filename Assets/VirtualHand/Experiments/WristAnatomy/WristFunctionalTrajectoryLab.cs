// GLM-H06-123 r2 (review hour1715): the functional wrist trajectory lab
// is a TARGET PRESENTER + FOLLOW EVALUATOR — it never moves the hand
// itself. r1 auto-submitted the trajectory through the anatomical route,
// which proved only that a preset replay submits, not that anyone
// FOLLOWED the trajectory. r2 separates the three concerns:
//   1. TARGET (automatic): SelectTrajectory + AdvanceTarget generate the
//      named trajectory's angles. No submission happens here.
//   2. USER CONTROL: the operator follows via the ACCEPTED anatomical
//      route (the anatomical lab's own controls/UI — its
//      SetAnatomicalAngles + SubmitNext path). The functional lab holds
//      no writer for it.
//   3. ACTUAL READBACK + SCORING: SampleActualWrist reads the
//      anatomical lab's readback layers; EvaluateHold credits in-band
//      hold time ONLY when the rig driver is connected AND the readback
//      gate filled from a NEW routed publication — a disconnected
//      driver (frozen final lane, stale echo) can never score.
//
// Honesty contract (spec v1 + review hour1715):
//   - targets are presented, never submitted, by this component;
//   - hold credit requires a FRESH authorized readback (new routed
//     revision per evaluation) AND a connected rig driver — the
//     authorized-input echo alone scores nothing;
//   - unknown names, nonfinite dt and unreadable actuals are REFUSED
//     with a typed reason before any metric changes;
//   - provenance stays MANUAL software command on the anatomical route.
using System;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.H06;
using Neuralife.VirtualHand.Experiments.WristAnatomy;

namespace Neuralife.VirtualHand.Experiments.WristFunctional
{
    public sealed class WristFunctionalTrajectoryLab : MonoBehaviour
    {
        [Tooltip("The accepted anatomical lab whose controls the user " +
                 "drives to follow the targets (same root or sibling; " +
                 "the sole authorized write path).")]
        public AnatomicalWristLabController anatomicalLab;

        [Tooltip("Seconds one trajectory step spans (AdvanceTarget " +
                 "advances the phase by dt/duration).")]
        public double phaseStep = 0.25;

        public const string TrajectoryCupTilt = "cup_tilt";
        public const string TrajectoryDialRotation = "dial_rotation";

        /// <summary>Trajectory names, in registration order.</summary>
        public static readonly string[] Trajectories =
        {
            TrajectoryCupTilt, TrajectoryDialRotation
        };

        /// <summary>Result of one actual-wrist sample (the readback is
        /// nullable — a sample is honest about NOT having read anything).</summary>
        public enum SampleStatus
        {
            Ok, AnatomicalLabMissing, NoFreshReadback
        }

        sealed class SideState
        {
            public string Name;
            public double Phase;
            // the last target the trajectory generated (degrees)
            public double FeDeg, RuDeg, PsDeg;
            public bool HasTarget;

            // follow metrics (only EvaluateHold writes these)
            public double HoldSeconds;
            public int InBandSamples;
            public int Evaluations;
            public double LastAngleErrorDeg = -1.0; // <0 = not yet measured
            public string LastHoldRefusal = "none";
            public long LastScoredRoutedRevision = -1;

            // presentation refusals
            public string LastRefusal = "none";

            public void Reset()
            {
                Name = null;
                Phase = 0;
                FeDeg = RuDeg = PsDeg = 0;
                HasTarget = false;
                HoldSeconds = 0;
                InBandSamples = 0;
                Evaluations = 0;
                LastAngleErrorDeg = -1;
                LastHoldRefusal = "none";
                LastScoredRoutedRevision = -1;
                LastRefusal = "none";
            }
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        SeatedHandSide _nextSide = SeatedHandSide.Right;

        SideState Side(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left : _right;

        // ---- 1. TARGET PRESENTATION (automatic; never submits) ----

        /// <summary>Selects and arms a named functional trajectory for the
        /// CURRENT side, resetting its phase. Unknown names are refused
        /// with a typed reason. (Spec function: SelectTrajectory.)</summary>
        public bool SelectTrajectory(string trajectoryName)
        {
            var s = Side(_nextSide);
            if (trajectoryName == null)
            {
                s.LastRefusal = "null-trajectory-name";
                return false;
            }
            if (Array.IndexOf(Trajectories, trajectoryName) < 0)
            {
                s.LastRefusal = "unknown-trajectory-" + trajectoryName;
                return false;
            }
            s.Name = trajectoryName;
            s.Phase = 0;
            s.HasTarget = false;
            s.LastRefusal = "none";
            return true;
        }

        /// <summary>Which side the NEXT target/evaluation addresses.</summary>
        public void SetNextSide(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left || side == SeatedHandSide.Right)
                _nextSide = side;
        }

        public SeatedHandSide NextSide => _nextSide;

        /// <summary>Advances the CURRENT side's trajectory by one step and
        /// updates the presented target angles. This is ALL the automatic
        /// layer does — the hand is not touched. Typed refusals: no armed
        /// trajectory, nonfinite/nonpositive dt.</summary>
        public bool AdvanceTarget(double dt)
        {
            var s = Side(_nextSide);
            if (s.Name == null)
            {
                s.LastRefusal = "no-armed-trajectory";
                return false;
            }
            if (!IsFinite(dt) || dt <= 0)
            {
                s.LastRefusal = "invalid-dt";
                return false;
            }
            s.Phase += dt / Math.Max(0.001, phaseStep);

            if (s.Name == TrajectoryCupTilt)
            {
                // cup tilt: the wrist tips the cup from a 10° pronation
                // rest toward a 25° extension and back (half-cycles); RU
                // and PS stay at their rest values
                var swing = 17.5 + 17.5 * Math.Sin(s.Phase * Math.PI / 2);
                s.FeDeg = swing - 10.0;
                s.RuDeg = 0;
                s.PsDeg = 0;
            }
            else
            {
                // dial rotation: a continuous pronation/supination sweep
                // of +-40 deg (turning a dial); FE and RU stay at rest
                s.PsDeg = 40.0 * Math.Sin(s.Phase * Math.PI / 4);
                s.FeDeg = 0;
                s.RuDeg = 0;
            }
            s.HasTarget = true;
            s.LastRefusal = "none";
            return true;
        }

        /// <summary>The presented target angles (degrees) for the side.
        /// HasTarget(side) says whether any target was presented yet.</summary>
        public void TargetAngles(SeatedHandSide side,
            out double feDeg, out double ruDeg, out double psDeg)
        {
            var s = Side(side);
            feDeg = s.FeDeg;
            ruDeg = s.RuDeg;
            psDeg = s.PsDeg;
        }

        public bool HasTarget(SeatedHandSide side) =>
            Side(side).HasTarget;

        public string LastRefusal(SeatedHandSide side) =>
            Side(side).LastRefusal;

        // ---- 2/3. ACTUAL READBACK + FOLLOW SCORING ----

        /// <summary>(Spec function: SampleActualWrist.) Reads the side's
        /// ACTUAL wrist from the anatomical lab's readback layers. The
        /// authorized readback is fresh ONLY when the anatomical readback
        /// gate's verdict is "none" — a frozen final lane (disconnected
        /// driver) leaves the gate on "readback-pending" and the last fill
        /// stale, and no score may be built on a stale echo.</summary>
        public SampleStatus SampleActualWrist(SeatedHandSide side,
            out AnatomicalWristPose accepted, out string refusal)
        {
            if (anatomicalLab == null)
            {
                accepted = default;
                refusal = "anatomical-lab-missing";
                return SampleStatus.AnatomicalLabMissing;
            }
            var readback = anatomicalLab.AcceptedReadback(side);
            var gate = anatomicalLab.LastRefusal(side);
            if (!readback.HasValue || gate != "none")
            {
                accepted = default;
                refusal = "no-fresh-readback";
                return SampleStatus.NoFreshReadback;
            }
            accepted = readback.Value;
            refusal = "none";
            return SampleStatus.Ok;
        }

        /// <summary>(Spec function: EvaluateHold.) Compares the side's
        /// actual readback against the presented target over one dt step.
        /// Returns true (and credits HoldSeconds) ONLY when:
        ///   - the rig driver is present AND enabled (a disconnected
        ///     driver scores nothing, even though the authorized-input
        ///     ingress keeps accepting), AND
        ///   - the readback gate filled from a NEW routed publication
        ///     since the previous scored evaluation (no scoring the same
        ///     echo twice), AND
        ///   - the max-channel angle error target-vs-actual is within
        ///     toleranceDeg.
        /// Otherwise returns false with a typed hold refusal and the
        /// hold time is left untouched.</summary>
        public bool EvaluateHold(SeatedHandSide side, double dt,
            double toleranceDeg)
        {
            var s = Side(side);
            s.Evaluations++;
            if (s.Name == null)
            {
                s.LastHoldRefusal = "no-armed-trajectory";
                return false;
            }
            if (!IsFinite(dt) || dt <= 0)
            {
                s.LastHoldRefusal = "invalid-dt";
                return false;
            }
            if (!s.HasTarget)
            {
                s.LastHoldRefusal = "no-presented-target";
                return false;
            }
            if (anatomicalLab == null)
            {
                s.LastHoldRefusal = "anatomical-lab-missing";
                return false;
            }
            // GATE 1: the rig driver must be connected. The driver is the
            // bone-write path; with it off the skeleton cannot follow and
            // any "in-band" verdict would be an authorized-input echo.
            var driver = anatomicalLab.SideDriver(side);
            if (driver == null || !driver.isActiveAndEnabled)
            {
                s.LastHoldRefusal = "driver-disconnected";
                return false;
            }
            // GATE 2: the authorized readback must be a FRESH fill from a
            // NEW routed publication — one evaluation consumes one fill.
            if (long.TryParse(ParseFilledRevision(
                    anatomicalLab.ReadbackGateDiagnostics(side)),
                    out var filledRev) &&
                filledRev == s.LastScoredRoutedRevision)
            {
                s.LastHoldRefusal = "readback-not-fresh";
                return false;
            }
            var status = SampleActualWrist(side, out var actual,
                out var sampleRefusal);
            if (status != SampleStatus.Ok)
            {
                s.LastHoldRefusal = sampleRefusal;
                return false;
            }
            var fe = actual.FlexionExtensionRad * 180.0 / Math.PI;
            var ru = actual.RadialUlnarRad * 180.0 / Math.PI;
            var ps = actual.PronationSupinationRad * 180.0 / Math.PI;
            var err = Math.Max(Math.Abs(s.FeDeg - fe),
                Math.Max(Math.Abs(s.RuDeg - ru),
                         Math.Abs(s.PsDeg - ps)));
            s.LastAngleErrorDeg = err;
            if (!IsFinite(err) || err > toleranceDeg)
            {
                s.LastHoldRefusal = "out-of-band";
                return false;
            }
            // all gates passed: exactly one dt of in-band hold per fresh
            // readback
            s.LastScoredRoutedRevision = filledRev;
            s.HoldSeconds += dt;
            s.InBandSamples++;
            s.LastHoldRefusal = "none";
            return true;
        }

        static string ParseFilledRevision(string diagnostics)
        {
            if (diagnostics == null) return "";
            const string marker = "filledRoutedRev=";
            var at = diagnostics.IndexOf(marker,
                StringComparison.Ordinal);
            return at < 0 ? ""
                : diagnostics.Substring(at + marker.Length).Trim();
        }

        /// <summary>The measured target-vs-actual angle error (degrees,
        /// max channel) from the last evaluation; -1 = not yet measured.
        /// The value is MEASURED, never assumed zero.</summary>
        public double AngleErrorDeg(SeatedHandSide side) =>
            Side(side).LastAngleErrorDeg;

        /// <summary>Accumulated in-band hold time (seconds).</summary>
        public double HoldSeconds(SeatedHandSide side) =>
            Side(side).HoldSeconds;

        public int InBandSamples(SeatedHandSide side) =>
            Side(side).InBandSamples;

        public int Evaluations(SeatedHandSide side) =>
            Side(side).Evaluations;

        public string LastHoldRefusal(SeatedHandSide side) =>
            Side(side).LastHoldRefusal;

        /// <summary>(Spec function: ResetSide.) Clears the side's armed
        /// trajectory, phase, presented target, metrics and refusals.
        /// Stale side state cannot leak into a new exercise.</summary>
        public void ResetSide(SeatedHandSide side)
        {
            Side(side).Reset();
        }

        /// <summary>Readable multi-line status: the presented TARGET, the
        /// user's accepted readback and the follow metrics are SEPARATELY
        /// labeled lines — presentation is never shown as motion.</summary>
        public string FunctionalStatus()
        {
            return "functional wrist trajectories (targets only — " +
                   "follow via the anatomical controls)\n" +
                   StatusSide(SeatedHandSide.Left) + "\n" +
                   StatusSide(SeatedHandSide.Right);
        }

        string StatusSide(SeatedHandSide side)
        {
            var s = Side(side);
            var target = s.HasTarget
                ? string.Format(CultureInfo.InvariantCulture,
                    "FE {0:F1} RU {1:F1} PS {2:F2} deg",
                    s.FeDeg, s.RuDeg, s.PsDeg)
                : "none presented";
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}: trajectory={1} target[{2}] presented={3} " +
                "user-follow: error={4:F2}deg hold={5:F2}s " +
                "in-band={6}/{7} last-refusal={8}/{9}",
                side, s.Name ?? "none", target,
                s.HasTarget ? "yes" : "no",
                s.LastAngleErrorDeg, s.HoldSeconds,
                s.InBandSamples, s.Evaluations,
                s.LastRefusal, s.LastHoldRefusal);
        }

        TextMesh _display;

        /// <summary>Operator channel for the saved scene: 1/2 select the
        /// trajectory, space advances one target step, R resets the side.
        /// The FOLLOW still happens only through the accepted anatomical
        /// controls — the keyboard presents targets, it does not move the
        /// hand. The display refreshes itself every frame.</summary>
        void Update()
        {
            if (_display == null)
            {
                var root = GameObject.Find(
                    AnatomicalWristLabController.RootName);
                if (root != null)
                {
                    var t = root.transform.Find("FunctionalDisplay");
                    _display = t != null
                        ? t.GetComponent<TextMesh>() : null;
                }
            }
            if (Input.GetKeyDown(KeyCode.Alpha1))
            {
                SetNextSide(SeatedHandSide.Right);
                SelectTrajectory(TrajectoryCupTilt);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha2))
            {
                SetNextSide(SeatedHandSide.Right);
                SelectTrajectory(TrajectoryDialRotation);
            }
            else if (Input.GetKeyDown(KeyCode.Space))
            {
                AdvanceTarget(phaseStep);
            }
            else if (Input.GetKeyDown(KeyCode.R))
            {
                ResetSide(SeatedHandSide.Right);
            }
            if (_display != null)
                _display.text = FunctionalStatus();
        }

        static bool IsFinite(double d) =>
            !double.IsNaN(d) && !double.IsInfinity(d);
    }
}
