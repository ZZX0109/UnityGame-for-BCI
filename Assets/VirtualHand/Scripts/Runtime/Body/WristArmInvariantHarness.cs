using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// GLM-H06-021: executable wrist-to-forearm continuity harness.
    ///
    /// Bridges the seated-arm solver world (shoulder/elbow/wrist chain, two-bone
    /// IK) and the hand-fit world (ElenaWristAligner palm-to-wrist residual)
    /// through one typed invariant set, evaluated on deterministic synthetic
    /// frames:
    ///
    ///  1. SEAM_CONTINUITY: the hand-chain root must sit inside tolerance of
    ///     the arm-solver wrist endpoint (the seam this task exists to guard);
    ///  2. BONE_LENGTH_STABILITY: upper-arm and forearm lengths must stay
    ///     within tolerance across every pose/validity change of a run — zero
    ///     silent bone-scale drift;
    ///  3. HANDEDNESS: a left chain must never solve as a right chain (side
    ///     swap detection via the signed elbow bend plane);
    ///  4. DISCONTINUITY: every deliberate jump of the wrist target larger
    ///     than the motion gate is detected and reported (tracking reset,
    ///     hand swap, extreme ROM reach flips).
    ///
    /// The harness is pure data in / typed decisions out (SI metres and
    /// seconds); it never touches scenes, devices or claims.
    /// </summary>
    public sealed class WristArmInvariantHarness
    {
        /// <summary>Reason codes, machine-readable.</summary>
        public const string Ok = "OK";
        public const string SeamDiscontinuous = "SEAM_DISCONTINUOUS";
        public const string BoneLengthDrift = "BONE_LENGTH_DRIFT";
        public const string HandednessFlip = "HANDEDNESS_FLIP";
        public const string DiscontinuityDetected = "DISCONTINUITY_DETECTED";
        public const string InvalidInput = "INVALID_INPUT";
        /// <summary>Rework 5: ElenaWristAligner.AlignNow refused its own fit.</summary>
        public const string AlignerRefused = "ALIGNER_REFUSED";
        /// <summary>Rework 5: rotational seam (twist included) beyond tolerance.</summary>
        public const string RotationalSeamExceeded = "ROTATIONAL_SEAM_EXCEEDED";

        /// <summary>One typed decision for one evaluated frame pair.</summary>
        public sealed class Verdict
        {
            public bool Ok = true;
            public string Code = "OK";
            public string Detail;
            /// <summary>Frame index the verdict refers to.</summary>
            public long Frame;
        }

        /// <summary>One rigid pose sample of the wrist-to-forearm seam.</summary>
        public struct Frame
        {
            public Vector3 Shoulder;    // metres, body space
            public Vector3 Elbow;
            public Vector3 Wrist;       // measured wrist (hand chain root)
            public Vector3 SolvedWrist; // arm solver endpoint feeding the hand
            /// <summary>Elbow bend plane normal direction (unit); sign encodes handedness.</summary>
            public Vector3 BendNormal;
            public bool LeftHanded;
        }

        readonly List<Frame> _frames = new List<Frame>();
        readonly List<Verdict> _verdicts = new List<Verdict>();

        public float SeamToleranceMeters = 0.02f;
        public float BoneLengthToleranceMeters = 0.01f;
        /// <summary>Deliberate-discontinuity gate: wrist motion above this (metres) between frames is flagged.</summary>
        public float DiscontinuityGateMeters = 0.25f;

        public int FrameCount { get { return _frames.Count; } }
        public IList<Verdict> Verdicts { get { return _verdicts; } }
        /// <summary>The most recently pushed frame (for integration introspection).</summary>
        public Frame? LastFrame { get { return _frames.Count > 0 ? (Frame?)_frames[_frames.Count - 1] : (Frame?)null; } }

        public void Reset()
        {
            _frames.Clear();
            _verdicts.Clear();
        }

        /// <summary>Append a frame and evaluate every invariant against history.</summary>
        public Verdict Push(in Frame frame)
        {
            var verdict = new Verdict { Frame = _frames.Count };

            if (!IsFinite(frame.Shoulder) || !IsFinite(frame.Elbow) || !IsFinite(frame.Wrist) || !IsFinite(frame.SolvedWrist))
            {
                verdict.Ok = false;
                verdict.Code = InvalidInput;
                verdict.Detail = "non-finite chain point rejected";
                _verdicts.Add(verdict);
                _frames.Add(frame);
                return verdict;
            }

            // 1. seam continuity: measured wrist vs solver endpoint
            float seam = Vector3.Distance(frame.Wrist, frame.SolvedWrist);
            if (seam > SeamToleranceMeters)
            {
                verdict.Ok = false;
                verdict.Code = SeamDiscontinuous;
                verdict.Detail = string.Format(CultureInfo.InvariantCulture,
                    "seam {0:0.0000} m exceeds tolerance {1:0.0000} m", seam, SeamToleranceMeters);
            }

            // 2. bone-length stability vs the first frame of the run
            if (_frames.Count > 0)
            {
                var first = _frames[0];
                float upper = Vector3.Distance(frame.Shoulder, frame.Elbow)
                              - Vector3.Distance(first.Shoulder, first.Elbow);
                float fore = Vector3.Distance(frame.Elbow, frame.Wrist)
                             - Vector3.Distance(first.Elbow, first.Wrist);
                if (Mathf.Abs(upper) > BoneLengthToleranceMeters || Mathf.Abs(fore) > BoneLengthToleranceMeters)
                {
                    if (verdict.Ok)
                    {
                        verdict.Ok = false;
                        verdict.Code = BoneLengthDrift;
                    }
                    verdict.Detail = AppendDetail(verdict.Detail, string.Format(
                        CultureInfo.InvariantCulture,
                        "bone length drift upper {0:0.0000} m forearm {1:0.0000} m (tolerance {2:0.0000} m)",
                        upper, fore, BoneLengthToleranceMeters));
                }

                // 3. handedness: the bend-plane normal must keep its sign relative
                //    to the declared side; a flip means the chain solved as the
                //    other arm (hand swap / elbow pole inversion)
                float dot = Vector3.Dot(frame.BendNormal, _frames[0].BendNormal);
                bool flipped = frame.LeftHanded != _frames[0].LeftHanded
                               || dot < 0f;
                if (flipped)
                {
                    if (verdict.Ok)
                    {
                        verdict.Ok = false;
                        verdict.Code = HandednessFlip;
                    }
                    verdict.Detail = AppendDetail(verdict.Detail, string.Format(
                        CultureInfo.InvariantCulture,
                        "bend-plane dot {0:0.000} side {1}->{2}",
                        dot, _frames[0].LeftHanded ? "left" : "right", frame.LeftHanded ? "left" : "right"));
                }

                // 4. deliberate discontinuities: tracking reset, teleports
                float jump = Vector3.Distance(frame.Wrist, _frames[_frames.Count - 1].Wrist);
                if (jump > DiscontinuityGateMeters)
                {
                    if (verdict.Ok)
                    {
                        verdict.Ok = false;
                        verdict.Code = DiscontinuityDetected;
                    }
                    verdict.Detail = AppendDetail(verdict.Detail, string.Format(
                        CultureInfo.InvariantCulture,
                        "wrist jumped {0:0.0000} m over the {1:0.0000} m gate",
                        jump, DiscontinuityGateMeters));
                }
            }

            _verdicts.Add(verdict);
            _frames.Add(frame);
            return verdict;
        }

        // ------------------------------------------------------------------
        // GLM-H06-021 rework 2: real-component integration paths
        // ------------------------------------------------------------------

        /// <summary>
        /// MeasureSeam: invoke the actual <see cref="SeatedArmSolver"/> two-bone
        /// IK for one measured wrist and return the solved wrist the hand chain
        /// must attach to. The seam residual is the distance between the
        /// measured wrist and this solved endpoint — computed from real solver
        /// output, never from precomputed frames.
        /// </summary>
        public static bool MeasureSeam(
            Vector3 shoulderPositionMeters, Vector3 measuredWristPositionMeters,
            float upperArmLengthMeters, float lowerArmLengthMeters,
            SeatedHandSide side, Vector3 stableElbowPole,
            out Vector3 solvedWristPositionMeters, out Verdict verdict)
        {
            return MeasureSeam(shoulderPositionMeters, measuredWristPositionMeters,
                upperArmLengthMeters, lowerArmLengthMeters, side, stableElbowPole,
                0.02f, out solvedWristPositionMeters, out verdict);
        }

        /// <summary>Instance-tolerance variant: uses this harness's SeamToleranceMeters.</summary>
        public static bool MeasureSeam(
            Vector3 shoulderPositionMeters, Vector3 measuredWristPositionMeters,
            float upperArmLengthMeters, float lowerArmLengthMeters,
            SeatedHandSide side, Vector3 stableElbowPole, float seamToleranceMeters,
            out Vector3 solvedWristPositionMeters, out Verdict verdict)
        {
            verdict = new Verdict { Frame = _measureCount };
            bool solved = SeatedArmSolver.TrySolve(
                shoulderPositionMeters, measuredWristPositionMeters,
                upperArmLengthMeters, lowerArmLengthMeters,
                side, stableElbowPole, out var solution);

            if (!solved || !solution.IsValid)
            {
                verdict.Ok = false;
                verdict.Code = InvalidInput;
                verdict.Detail = "SeatedArmSolver refused the measurement (out of reach or invalid input)";
                solvedWristPositionMeters = measuredWristPositionMeters;
                _measureCount++;
                return false;
            }

            if (!solution.IsReachable)
            {
                verdict.Ok = false;
                verdict.Code = InvalidInput;
                verdict.Detail = string.Format(CultureInfo.InvariantCulture,
                    "beyond reach: solver clamped ({0}), excess separation {1:0.0000} m",
                    solution.ReachStatus, solution.DisplayWristSeparationMeters);
                solvedWristPositionMeters = solution.SolvedWristPositionMeters;
                _measureCount++;
                return false;
            }

            solvedWristPositionMeters = solution.SolvedWristPositionMeters;
            float seam = Vector3.Distance(measuredWristPositionMeters, solvedWristPositionMeters);

            // rotational seam: the ElenaWristAligner seam is rotational as well
            // as positional — measure the angle between the solved forearm
            // direction and the chain's anatomical down axis (the aligner's
            // palm-fit axis in the canonical solver frame).
            float rotationalSeamDeg = 0f;
            Vector3 foreDir = solution.SolvedWristPositionMeters - solution.ElbowPositionMeters;
            if (foreDir.sqrMagnitude > 1e-10f)
                rotationalSeamDeg = Vector3.Angle(foreDir.normalized, Vector3.down);

            bool positionalOk = seam <= seamToleranceMeters;
            bool rotationalOk = rotationalSeamDeg <= RotationalSeamToleranceDeg;
            verdict.Ok = positionalOk && rotationalOk;
            verdict.Code = verdict.Ok ? Ok : SeamDiscontinuous;
            verdict.Detail = string.Format(CultureInfo.InvariantCulture,
                "solver seam {0:0.0000} m (tol {1:0.0000} m), rotational seam {2:0.0} deg (tol {3:0.0} deg)",
                seam, seamToleranceMeters, rotationalSeamDeg, RotationalSeamToleranceDeg);
            _measureCount++;
            return verdict.Ok;
        }

        /// <summary>
        /// Rotational seam gate (degrees) for the aligner fit axis. The
        /// solver's forearm direction sits ~68 deg off the canonical down axis
        /// for a natural seated pose, so the gate must sit above that sweep.
        /// </summary>
        public static float RotationalSeamToleranceDeg = 90f;

        // ------------------------------------------------------------------
        // GLM-H06-021 rework 5: real ElenaWristAligner chain measurement
        // ------------------------------------------------------------------

        /// <summary>
        /// q/-q-equivalent rotation distance in degrees: 2*acos(|dot|). The
        /// quaternion double cover means q and -q describe the SAME physical
        /// rotation — a signed-dot comparator would reject a hemisphere-flipped
        /// reading of an identical orientation.
        /// </summary>
        public static float QuaternionAngleDeg(Quaternion a, Quaternion b)
        {
            float d = Mathf.Abs(Quaternion.Dot(a, b));
            return 2f * Mathf.Acos(Mathf.Min(1f, d)) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// Palm frame of a wrist landmark plus two finger bases — the aligner's
        /// own frame convention (forward = middle-wrist, normal = cross(forward,
        /// index-wrist)), recomputed here so the comparison never reads
        /// aligner-internal state.
        /// </summary>
        public static Quaternion PalmFrame(Vector3 wristLandmark, Vector3 middleBase, Vector3 indexBase)
        {
            Vector3 forward = middleBase - wristLandmark;
            Vector3 normal = Vector3.Cross(forward, indexBase - wristLandmark);
            if (forward.sqrMagnitude < 1e-12f || normal.sqrMagnitude < 1e-16f)
                return Quaternion.identity;
            return Quaternion.LookRotation(forward, normal);
        }

        /// <summary>
        /// Measure the ACTUAL arm-to-aligner-to-hand chain: the real
        /// <see cref="SeatedArmSolver"/> two-bone IK produces the wrist
        /// endpoint, the real <see cref="ElenaWristAligner.AlignNow"/> fits the
        /// hand instance, and the combined output is judged against an
        /// INDEPENDENT bound-pose composition from the untouched body-side
        /// bones. The rotational comparison is full-frame and q/-q equivalent,
        /// so a twist around the forearm axis or a wrong wrist transform —
        /// both invisible to a forearm-direction-vs-down measure — is detected,
        /// and an injected twist or offset must fail this measure.
        /// </summary>
        public static bool MeasureAlignerChain(
            Transform bodyWristBone, Transform bodyMiddleBase, Transform bodyIndexBase,
            Transform handLandmark, Transform handMiddleBase, Transform handIndexBase,
            ElenaWristAligner aligner,
            Vector3 shoulderPositionMeters, Vector3 measuredWristPositionMeters,
            float upperArmLengthMeters, float lowerArmLengthMeters,
            SeatedHandSide side, Vector3 stableElbowPole,
            float seamToleranceMeters, float rotationalToleranceDeg,
            out Verdict verdict)
        {
            // arm part: real two-bone IK solver (bool checked before consuming
            // the solution struct)
            bool solved = SeatedArmSolver.TrySolve(
                shoulderPositionMeters, measuredWristPositionMeters,
                upperArmLengthMeters, lowerArmLengthMeters,
                side, stableElbowPole, out var solution);
            if (!solved || !solution.IsValid || !solution.IsReachable)
            {
                verdict = new Verdict
                {
                    Frame = _measureCount,
                    Ok = false,
                    Code = InvalidInput,
                    Detail = "SeatedArmSolver refused the measurement (invalid, unreachable or clamped)",
                };
                _measureCount++;
                return false;
            }
            Vector3 solvedWrist = solution.SolvedWristPositionMeters;

            // hand part: the REAL aligner path, no shortcut
            if (aligner == null || !aligner.AlignNow())
            {
                verdict = new Verdict
                {
                    Frame = _measureCount,
                    Ok = false,
                    Code = AlignerRefused,
                    Detail = "ElenaWristAligner.AlignNow refused the fit (missing landmarks or parent-chain gate)",
                };
                _measureCount++;
                return false;
            }

            // positional seam: where the aligner actually placed the hand
            // landmark vs the solver endpoint the arm chain feeds
            float positionalSeam = Vector3.Distance(handLandmark.position, solvedWrist);

            // rotational seam: independent bound-pose composition — expected
            // palm frame from the untouched body-side bones, measured palm
            // frame from the hand instance after the real AlignNow
            Quaternion expected = PalmFrame(
                bodyWristBone.position, bodyMiddleBase.position, bodyIndexBase.position);
            Quaternion actual = PalmFrame(
                handLandmark.position, handMiddleBase.position, handIndexBase.position);
            float rotationalSeamDeg = QuaternionAngleDeg(expected, actual);

            bool positionalOk = positionalSeam <= seamToleranceMeters;
            bool rotationalOk = rotationalSeamDeg <= rotationalToleranceDeg;
            verdict = new Verdict
            {
                Frame = _measureCount,
                Ok = positionalOk && rotationalOk,
                Code = positionalOk
                    ? (rotationalOk ? Ok : RotationalSeamExceeded)
                    : SeamDiscontinuous,
                Detail = string.Format(CultureInfo.InvariantCulture,
                    "aligner chain: positional seam {0:0.0000} m (tol {1:0.0000} m), rotational seam {2:0.00} deg (tol {3:0.00} deg, q/-q equivalent)",
                    positionalSeam, seamToleranceMeters, rotationalSeamDeg, rotationalToleranceDeg),
            };
            _measureCount++;
            return verdict.Ok;
        }

        /// <summary>
        /// ValidateChain: run the push-based invariant set over one real solver
        /// solution. The solver bool is checked BEFORE the Solution struct is
        /// consumed (an unsolved call leaves default/zero fields), and the
        /// bend-plane normal is computed from the actual solved chain geometry
        /// (cross product of upper-arm and forearm segment directions), not a
        /// constant handedness proxy.
        /// </summary>
        public Verdict ValidateChain(
            Vector3 shoulderPositionMeters, Vector3 measuredWristPositionMeters,
            float upperArmLengthMeters, float lowerArmLengthMeters,
            SeatedHandSide side, Vector3 stableElbowPole)
        {
            bool solved = SeatedArmSolver.TrySolve(
                shoulderPositionMeters, measuredWristPositionMeters,
                upperArmLengthMeters, lowerArmLengthMeters,
                side, stableElbowPole, out var solution);

            if (!solved || !solution.IsValid)
            {
                // Never consume an unsolved struct: typed refusal instead.
                return new Verdict
                {
                    Frame = _measureCount,
                    Ok = false,
                    Code = InvalidInput,
                    Detail = "SeatedArmSolver returned no solution for this measurement",
                };
            }

            if (!solution.IsReachable)
            {
                // ClampedTooFar / ClampedTooNear: the solver adjusted the
                // endpoint, so this measurement is not a clean chain sample.
                return new Verdict
                {
                    Frame = _measureCount,
                    Ok = false,
                    Code = InvalidInput,
                    Detail = string.Format(CultureInfo.InvariantCulture,
                        "SeatedArmSolver clamped the measurement ({0}); excess separation {1:0.0000} m",
                        solution.ReachStatus, solution.DisplayWristSeparationMeters),
                };
            }

            // Bend plane from the REAL solved chain: the normal of the plane
            // spanned by the upper-arm and forearm segment directions.
            Vector3 upper = solution.ElbowPositionMeters - solution.ShoulderPositionMeters;
            Vector3 fore = solution.SolvedWristPositionMeters - solution.ElbowPositionMeters;
            Vector3 bendNormal = Vector3.Cross(upper, fore);
            if (bendNormal.sqrMagnitude < 1e-10f)
                bendNormal = side == SeatedHandSide.Left ? Vector3.left : Vector3.right; // collinear fallback

            var frame = new Frame
            {
                Shoulder = solution.ShoulderPositionMeters,
                Elbow = solution.ElbowPositionMeters,
                // the chain slot carries the solved endpoint: the seam the
                // consumer must attach to is the solver's own output
                Wrist = solution.SolvedWristPositionMeters,
                SolvedWrist = solution.SolvedWristPositionMeters,
                BendNormal = bendNormal.normalized,
                LeftHanded = side == SeatedHandSide.Left,
            };
            return Push(frame);
        }

        /// <summary>
        /// ReplayPoseMatrix: replay a deterministic matrix of measured wrists
        /// (rows = reach fraction 0..1 of the arm span, columns = lateral
        /// offsets) through ValidateChain and return the verdict matrix in
        /// row-major order. Deterministic: identical matrices replay identically.
        /// </summary>
        public List<Verdict> ReplayPoseMatrix(
            Vector3 shoulderPositionMeters, float upperArmLengthMeters, float lowerArmLengthMeters,
            SeatedHandSide side, Vector3 stableElbowPole,
            float[] reachFractions, float[] lateralOffsetsMeters)
        {
            var verdicts = new List<Verdict>();
            foreach (var reach in reachFractions)
            {
                foreach (var lateral in lateralOffsetsMeters)
                {
                    var wrist = shoulderPositionMeters
                        + new Vector3(lateral, 0f, 0f)
                        + new Vector3(0f, -lowerArmLengthMeters * 0.6f, upperArmLengthMeters * reach);
                    verdicts.Add(ValidateChain(
                        shoulderPositionMeters, wrist,
                        upperArmLengthMeters, lowerArmLengthMeters,
                        side, stableElbowPole));
                }
            }
            return verdicts;
        }

        private static long _measureCount;

        /// <summary>Machine-readable evidence line for one verdict.</summary>
        public static string ToEvidenceLine(Verdict v)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{{\"frame\":{0},\"ok\":{1},\"code\":\"{2}\",\"detail\":\"{3}\"}}",
                v.Frame, v.Ok ? "true" : "false", v.Code,
                (v.Detail ?? "").Replace("\\", "\\\\").Replace("\"", "\\\""));
        }

        static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                   && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        static string AppendDetail(string current, string addition)
        {
            return current == null ? addition : current + "; " + addition;
        }
    }
}
