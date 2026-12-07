// GLM-H06-123 r3 (review hour1745): the functional wrist trajectory lab
// is a TARGET PRESENTER + FOLLOW EVALUATOR — it never moves the hand
// itself. r2 scored against the routed snapshot's decomposed authorized
// INPUT (LastAccepted), which the review correctly rejected as an input
// echo, not the rig's output. r3 scores against the REAL Elena wrist
// bone: the live Transform read (ResolveRigWrist), its localRotation
// decomposed by the SAME frozen anatomical convention, cross-checked
// against the authorized-input layer with the H06-122 measured
// input-vs-rig error. Timing is validated explicitly: the readback
// revision must parse AND be new, the driver must be connected. The
// rig-vs-input fidelity error is RECORDED as a trace for the operator
// and tests (H06-122-accepted as-is semantics) - it is not a scoring
// gate.
//
// Layers (each labeled as what it is, never merged):
//   TARGET   - presented angles (automatic; nothing submits)
//   AUTH     - what the accepted chain admitted (anatomical readback)
//   RIG      - what the Elena skeleton actually rendered (the bone)
//
// Honesty contract (spec v1 + reviews hour1715/hour1745):
//   - targets are presented, never submitted, by this component;
//   - hold credit requires a connected rig driver AND a FRESH authorized
//     readback (new routed revision, parse failure REFUSES) AND the rig
//     bone's decomposed actual angles inside the tolerance band; the
//     input-vs-rig fidelity error is traced, never used to refuse;
//   - unknown names, nonfinite dt and unreadable actuals are REFUSED
//     with a typed reason before any metric changes;
//   - bilateral operation: Tab toggles the operated side; every operator
//     key acts on the CURRENT side (no Right hardcoding);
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

        [Tooltip("r3: the rig-actual wrist Transforms (the display-chain " +
                 "roots the router's accepted Final lane actually " +
                 "positions, via the accepted ControllerHandPair -> " +
                 "FirstPersonWrist path). Index 0 = left, 1 = right. " +
                 "Scoring reads the WORLD rotation here — the real " +
                 "rendered wrist, not an input echo.")]
        public Transform[] rigWristActual = new Transform[2];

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

        /// <summary>Result of one rig-bone sample.</summary>
        public enum SampleStatus
        {
            Ok, AnatomicalLabMissing, RigBoneMissing, DecomposeRefused,
            NoFreshReadback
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
            public double LastTargetErrorDeg = -1.0;  // <0 = not yet measured
            public double LastRigFidelityDeg = -1.0;  // <0 = not yet measured
            public string LastHoldRefusal = "none";
            public long LastScoredRoutedRevision = -1;
            public AnatomicalWristMotionMapper Mapper;

            // r3: the Elena bone's REST localRotation, captured at scene
            // load BEFORE any submission. The rig's rest pose is not the
            // identity, so honest anatomical decomposition is
            // rest-relative: rel = inverse(rest) * current.
            public Quaternion RestWorld;
            public bool HasRest;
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
                LastTargetErrorDeg = -1;
                LastRigFidelityDeg = -1;
                LastHoldRefusal = "none";
                LastScoredRoutedRevision = -1;
                LastRefusal = "none";
                // keep Mapper + RestWorld: the frozen convention and the
                // rig's rest pose are side-stable scene facts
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

        // ---- 2/3. RIG-BONE ACTUAL + FOLLOW SCORING ----

        /// <summary>Builds (per side, cached) the decomposition mapper
        /// with the SAME frozen axis convention and provenance the
        /// accepted anatomical lab uses.</summary>
        AnatomicalWristMotionMapper Decomposer(SeatedHandSide side)
        {
            var s = Side(side);
            if (s.Mapper == null)
            {
                var wristSide = side == SeatedHandSide.Left
                    ? WristSide.Left : WristSide.Right;
                s.Mapper = new AnatomicalWristMotionMapper(
                    AnatomicalWristCalibration.Neutral(wristSide),
                    anatomicalLab != null
                        ? anatomicalLab.AxisProvenance(side)
                        : AnatomicalWristMotionMapper
                            .ProvenanceSoftwareReference);
            }
            return s.Mapper;
        }

        /// <summary>Captures the side's rig-actual REST world rotation —
        /// call only while the display chain stands at anatomical zero
        /// (scene load / reset, before any wrist submission). Honest
        /// decomposition is rest-relative: rel = inverse(rest) * current.
        /// r3 reads the REAL rendered wrist Transform (the router's
        /// accepted FirstPersonWrist output), not an input echo.</summary>
        public bool CaptureRestPose(SeatedHandSide side)
        {
            if (anatomicalLab == null) return false;
            var t = RigActual(side);
            if (t == null) return false;
            Side(side).RestWorld = t.rotation;
            Side(side).HasRest = true;
            return true;
        }

        Transform RigActual(SeatedHandSide side) =>
            side == SeatedHandSide.Left
                ? rigWristActual[0] : rigWristActual[1];

        /// <summary>Captures rest poses for BOTH sides (scene-load
        /// time).</summary>
        public void CaptureRestPoses()
        {
            CaptureRestPose(SeatedHandSide.Left);
            CaptureRestPose(SeatedHandSide.Right);
        }

        /// <summary>Both rest poses captured (tests assert this).</summary>
        public bool RestPosesCaptured =>
            Side(SeatedHandSide.Left).HasRest &&
            Side(SeatedHandSide.Right).HasRest;

        /// <summary>(Spec function: SampleActualWrist.) Reads the side's
        /// ACTUAL wrist from the REAL rendered wrist Transform (review
        /// hour1745: not from the routed snapshot's authorized-input
        /// echo). The rest-relative WORLD rotation is decomposed by the
        /// frozen convention; the residual validates it. The world-frame
        /// reading is valid because the accepted display chain applies
        /// the Final-lane wrist rotation to this very Transform.</summary>
        public SampleStatus SampleActualWrist(SeatedHandSide side,
            out AnatomicalWristPose actual, out string refusal)
        {
            actual = default;
            if (anatomicalLab == null)
            {
                refusal = "anatomical-lab-missing";
                return SampleStatus.AnatomicalLabMissing;
            }
            var t = RigActual(side);
            if (t == null)
            {
                refusal = "rig-bone-missing";
                return SampleStatus.RigBoneMissing;
            }
            var s = Side(side);
            if (!s.HasRest)
            {
                refusal = "rig-rest-uncaptured";
                return SampleStatus.DecomposeRefused;
            }
            try
            {
                var rel = Quaternion.Inverse(s.RestWorld) * t.rotation;
                actual = Decomposer(side).DecomposePose(rel);
            }
            catch (ArgumentOutOfRangeException)
            {
                // outside the calibrated ROM cone: honest refusal, no
                // fabricated angles
                refusal = "decompose-out-of-rom";
                return SampleStatus.DecomposeRefused;
            }
            refusal = "none";
            return SampleStatus.Ok;
        }

        /// <summary>(Spec function: EvaluateHold.) Compares the side's
        /// REAL rig-bone output against the presented target over one dt
        /// step. Returns true (and credits HoldSeconds) ONLY when:
        ///   - the rig driver is present AND enabled (a disconnected
        ///     driver scores nothing, even though the authorized-input
        ///     ingress keeps accepting), AND
        ///   - the authorized readback gate filled from a NEW routed
        ///     publication whose revision PARSES (parse failure refuses —
        ///     no default-revision-0 first scoring), AND
        ///   - the rig bone's decomposed actual angles are within
        ///     toleranceDeg of the target (max channel), AND
        ///   - the input-vs-rig fidelity error is recorded as a trace
        ///     (as-is per the H06-122-accepted semantics, never a gate).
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
            // GATE 2: the authorized readback must carry a NEW routed
            // revision, and the revision string must PARSE — a parse
            // failure is a refusal, never a free pass (review hour1745).
            if (!long.TryParse(ParseFilledRevision(
                    anatomicalLab.ReadbackGateDiagnostics(side)),
                    out var filledRev))
            {
                s.LastHoldRefusal = "revision-unparseable";
                return false;
            }
            if (filledRev == s.LastScoredRoutedRevision)
            {
                s.LastHoldRefusal = "readback-not-fresh";
                return false;
            }
            // GATE 3: the REAL rig bone's decomposed angles
            var status = SampleActualWrist(side, out var actual,
                out var sampleRefusal);
            if (status != SampleStatus.Ok)
            {
                s.LastHoldRefusal = sampleRefusal switch
                {
                    "rig-bone-missing" => "rig-bone-missing",
                    "decompose-out-of-rom" => "decompose-out-of-rom",
                    "rig-rest-uncaptured" => "rig-rest-uncaptured",
                    _ => "no-fresh-readback"
                };
                return false;
            }
            var fe = actual.FlexionExtensionRad * 180.0 / Math.PI;
            var ru = actual.RadialUlnarRad * 180.0 / Math.PI;
            var ps = actual.PronationSupinationRad * 180.0 / Math.PI;
            var err = Math.Max(Math.Abs(s.FeDeg - fe),
                Math.Max(Math.Abs(s.RuDeg - ru),
                         Math.Abs(s.PsDeg - ps)));
            s.LastTargetErrorDeg = err;
            if (!IsFinite(err) || err > toleranceDeg)
            {
                s.LastHoldRefusal = "out-of-band";
                return false;
            }
            // TRACE (not a gate): the H06-122-accepted semantics report
            // the input-vs-rig error as-is (the two layers sit on
            // different reference points), so it is recorded for the
            // operator and tests but never used to refuse a follow.
            s.LastRigFidelityDeg = anatomicalLab.RigInputError(side)
                .RotErrDeg;
            // all gates passed: one dt of in-band hold per fresh readback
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

        /// <summary>The measured target-vs-RIG-BONE angle error (degrees,
        /// max channel) from the last evaluation; -1 = not yet measured.
        /// The value is MEASURED against the bone, never assumed zero.</summary>
        public double AngleErrorDeg(SeatedHandSide side) =>
            Side(side).LastTargetErrorDeg;

        /// <summary>The measured authorized-input vs rig-bone fidelity
        /// angle (degrees) from the last evaluation; -1 = not measured.</summary>
        public double RigFidelityDeg(SeatedHandSide side) =>
            Side(side).LastRigFidelityDeg;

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

        /// <summary>Operator key handling, extracted so tests can drive
        /// the SAME code path Update() does (batchmode cannot inject
        /// keyboard events). Tab toggles the operated side; 1/2 arm the
        /// trajectories; Space advances one target step; R resets the
        /// side. Everything acts on the CURRENT side — bilateral by
        /// construction (review hour1745: no Right hardcoding).</summary>
        public bool HandleOperatorKey(KeyCode key)
        {
            if (key == KeyCode.Tab)
            {
                SetNextSide(_nextSide == SeatedHandSide.Right
                    ? SeatedHandSide.Left : SeatedHandSide.Right);
                return true;
            }
            switch (key)
            {
                case KeyCode.Alpha1:
                    SelectTrajectory(TrajectoryCupTilt);
                    return true;
                case KeyCode.Alpha2:
                    SelectTrajectory(TrajectoryDialRotation);
                    return true;
                case KeyCode.Space:
                    AdvanceTarget(phaseStep);
                    return true;
                case KeyCode.R:
                    ResetSide(_nextSide);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Readable multi-line status: the presented TARGET, the
        /// rig-bone actual and the follow metrics are SEPARATELY labeled
        /// per side — presentation is never shown as motion.</summary>
        public string FunctionalStatus()
        {
            return "functional wrist trajectories (targets only — " +
                   "follow via the anatomical controls; Tab toggles " +
                   "side)\n" +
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
                "{0}{1}: trajectory={2} target[{3}] presented={4} " +
                "follow: targetErr={5:F2}deg rigFidelity={6:F2}deg " +
                "hold={7:F2}s in-band={8}/{9} refusals={10}/{11}",
                side, side == _nextSide ? "*" : "",
                s.Name ?? "none", target,
                s.HasTarget ? "yes" : "no",
                s.LastTargetErrorDeg, s.LastRigFidelityDeg,
                s.HoldSeconds, s.InBandSamples, s.Evaluations,
                s.LastRefusal, s.LastHoldRefusal);
        }

        [Tooltip("r4: read-only visual proxies for the actual wrist bones " +
                 "(index 0 = left, 1 = right). The lab copies each bone's " +
                 "world pose onto its marker every frame so the operator " +
                 "can SEE the actual rig output; the markers are pure " +
                 "visuals and never feed back into any write path.")]
        public Transform[] wristMarkers = new Transform[2];

        TextMesh _display;

        /// <summary>Captures the rig-bone rest poses while the scene
        /// stands at anatomical zero (before any submission).</summary>
        void Start()
        {
            CaptureRestPoses();
        }

        /// <summary>The scene's operator channel: keys act on the CURRENT
        /// side; the display refreshes itself every frame.</summary>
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
            if (Input.GetKeyDown(KeyCode.Tab)) HandleOperatorKey(KeyCode.Tab);
            if (Input.GetKeyDown(KeyCode.Alpha1)) HandleOperatorKey(KeyCode.Alpha1);
            if (Input.GetKeyDown(KeyCode.Alpha2)) HandleOperatorKey(KeyCode.Alpha2);
            if (Input.GetKeyDown(KeyCode.Space)) HandleOperatorKey(KeyCode.Space);
            if (Input.GetKeyDown(KeyCode.R)) HandleOperatorKey(KeyCode.R);
            if (_display != null)
                _display.text = FunctionalStatus();
            SyncWristMarkers();
        }

        /// <summary>r4: mirror the ACTUAL wrist-bone world poses onto the
        /// visual markers (read-only feedback; no write path involved).</summary>
        void SyncWristMarkers()
        {
            if (anatomicalLab == null) return;
            for (int i = 0; i < 2; i++)
            {
                var marker = wristMarkers[i];
                if (marker == null) continue;
                var side = i == 0
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                var bone = anatomicalLab.ResolveRigWrist(side);
                if (bone == null) continue;
                marker.SetPositionAndRotation(bone.position, bone.rotation);
            }
        }

        static bool IsFinite(double d) =>
            !double.IsNaN(d) && !double.IsInfinity(d);
    }
}
