// GLM-H06-122: the operable anatomical wrist lab. A saved bilateral Elena
// scene where a person (or test) drives left/right FE, RU and forearm PS
// through the ACCEPTED AnatomicalWristMotionMapper and submits the composed
// quaternion via the ACCEPTED NeuralifeDemoController.SubmitWrist — the
// ONLY write path (no direct Transform mutation anywhere). The side's 20
// finger channels and wrist position are preserved by SubmitWrist itself.
//
// Data contract (spec v1):
//   - angles in UI degrees, converted to radians internally;
//   - provenance MANUAL software command; the axis provenance is the
//     mapper's own label (bone-readback or software-reference), shown
//     verbatim per side;
//   - the display shows the ACTUAL accepted readback (DecomposePose of the
//     submitted quaternion) beside the target, with the residual;
//   - invalid input (nonfinite, out of the mapper's ROM cone) is REJECTED
//     before any submit; the previously accepted pose stays untouched.
using System;
using UnityEngine;
using Neuralife.VirtualHand.H06;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy
{
    public sealed class AnatomicalWristLabController : MonoBehaviour
    {
        [Tooltip("The demo controller owning the accepted SubmitWrist path.")]
        public NeuralifeDemoController demo;

        [Tooltip("Axis provenance label for the mappers (spec: explicit " +
                 "software-reference/bone-readback calibration label).")]
        public string axisProvenance =
            AnatomicalWristMotionMapper.ProvenanceSoftwareReference;

        public const string RootName = "AnatomicalWristLabRoot";
        public const string DisplayRootName = "WristDisplay";

        sealed class SideState
        {
            // UI degrees (the operator's unit); converted on submit
            public double FlexionExtDeg;
            public double RadialUlnarDeg;
            public double PronationSupDeg;
            public AnatomicalWristMotionMapper Mapper;
            public AnatomicalWristPose? LastAccepted;
            // r2 (review hour17): the ACTUAL readback source - the wrist
            // position the authorized chain accepted, shown separately
            // from any commanded/hardcoded value
            public Vector3? LastActualPositionM;
            public bool ReadbackPending;
            public string LastRefusal = "none";
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        SeatedHandSide _nextSide = SeatedHandSide.Right;

        long _sequence;

        // ---- saved-lab scene identity (runtime-visible so PlayMode tests
        // can load and self-heal without an editor dependency) ----
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/AnatomicalWristLab.unity";

        /// <summary>r1: the saved scene may predate the yaw-180 display
        /// pose — heal it idempotently (the TextMesh readable face is
        /// local -Z, the capture camera sits at +Z).</summary>
        public static void EnsureDisplayFacing(Transform display)
        {
            if (display != null)
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
        }

        /// <summary>Idempotent build-settings registration for the lab
        /// scene.</summary>
        public static void EnsureInSceneBuildSettings()
        {
#if UNITY_EDITOR
            var enabled = new System.Collections.Generic.List<
                UnityEditor.EditorBuildSettingsScene>(
                UnityEditor.EditorBuildSettings.scenes);
            if (!enabled.Exists(s => s.path == LabScenePath))
            {
                enabled.Add(new UnityEditor.EditorBuildSettingsScene(
                    LabScenePath, true));
                UnityEditor.EditorBuildSettings.scenes = enabled.ToArray();
            }
#endif
        }

        SideState Side(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left : _right;

        static NeuralifeDemoController.DemoHand Hand(SeatedHandSide side) =>
            side == SeatedHandSide.Left
                ? NeuralifeDemoController.DemoHand.Left
                : NeuralifeDemoController.DemoHand.Right;

        /// <summary>Which side the NEXT submission drives (bilateral lab).</summary>
        public void SetNextSide(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left || side == SeatedHandSide.Right)
                _nextSide = side;
        }

        public SeatedHandSide NextSide => _nextSide;

        /// <summary>Sets the three anatomical channels for the CURRENT side
        /// (degrees, operator unit) WITHOUT submitting; SubmitNext does the
        /// authorized submission. Nonfinite input is refused here.</summary>
        public bool SetAnatomicalAngles(double flexionExtDeg,
            double radialUlnarDeg, double pronationSupDeg)
        {
            var s = Side(_nextSide);
            if (!IsFinite(flexionExtDeg) || !IsFinite(radialUlnarDeg) ||
                !IsFinite(pronationSupDeg))
            {
                s.LastRefusal = "nonfinite-angle";
                return false;
            }
            s.FlexionExtDeg = flexionExtDeg;
            s.RadialUlnarDeg = radialUlnarDeg;
            s.PronationSupDeg = pronationSupDeg;
            return true;
        }

        static bool IsFinite(double d) =>
            !double.IsNaN(d) && !double.IsInfinity(d);

        /// <summary>
        /// Submits the CURRENT side's anatomical pose through the accepted
        /// chain: mapper (calibrated axes, ROM cone) -> composed quaternion
        /// -> demo.SubmitWrist (which preserves the side's finger channels
        /// and wrist position). Returns false with LastRefusal on any
        /// invalid input; the previous accepted pose stays untouched.
        /// </summary>
        public bool SubmitNext()
        {
            if (demo == null)
            {
                Side(_nextSide).LastRefusal = "demo-controller-missing";
                return false;
            }
            var s = Side(_nextSide);
            try
            {
                var pose = new AnatomicalWristPose
                {
                    PronationSupinationRad =
                        s.PronationSupDeg * Math.PI / 180.0,
                    FlexionExtensionRad =
                        s.FlexionExtDeg * Math.PI / 180.0,
                    RadialUlnarRad = s.RadialUlnarDeg * Math.PI / 180.0,
                };
                if (s.Mapper == null)
                {
                    // the mapper's WristSide enum vs the lab's
                    // SeatedHandSide: map explicitly.
                    var wristSide = _nextSide == SeatedHandSide.Left
                        ? WristSide.Left : WristSide.Right;
                    s.Mapper = new AnatomicalWristMotionMapper(
                        AnatomicalWristCalibration.Neutral(wristSide),
                        axisProvenance);
                }
                // ROM validation happens INSIDE ComposeCommand
                // (ArgumentOutOfRangeException on violation) — surface it
                // as a typed refusal instead of an exception.
                Quaternion command = s.Mapper.ComposeCommand(pose);
                // the wrist POSITION comes from the Host's authorized snapshot
                // (r2, review hour17): if the side already has an authorized
                // wrist, keep ITS position - the lab must not teleport the
                // hand root to a hardcoded spot
                var position = WristPositionFor(_nextSide);
                if (demo.TryGetSnapshot(_nextSide, out var snapshot) &&
                    snapshot.Active && snapshot.HasWrist)
                    position = snapshot.WristPositionM;
                bool ok = demo.SubmitWrist(
                    Hand(_nextSide), position, command);
                if (!ok)
                {
                    s.LastRefusal = "submit-wrist-refused";
                    return false;
                }
                _sequence++;
                // r2 (review hour17): the ACTUAL readback comes from the
                // AUTHORIZED SNAPSHOT on the Host's input chain - the same
                // values the routed frame carries - not from re-decomposing
                // the outgoing command. The snapshot may publish a frame
                // LATER (the chain is asynchronous), so a missing wrist in
                // this exact frame only marks the readback pending: the
                // Update refresher fills it in as soon as the chain
                // publishes, and a MISMATCH then shows as a difference.
                s.ReadbackPending = true;
                RefreshReadback(_nextSide, s);
                s.LastRefusal = s.LastAccepted != null ? "none" : "readback-pending";
                return true;
            }
            catch (ArgumentOutOfRangeException ex)
            {
                s.LastRefusal = "rom-violation: " + ex.ParamName;
                return false;
            }
            catch (ArgumentException ex)
            {
                s.LastRefusal = "invalid-calibration: " + ex.ParamName;
                return false;
            }
        }

        Vector3 WristPositionFor(SeatedHandSide side) =>
            side == SeatedHandSide.Left
                ? new Vector3(-0.08f, 0.03f, 0f)
                : new Vector3(0.08f, 0.03f, 0f);

        /// <summary>Neutral reset for ONE side (the calibrated neutral
        /// quaternion, zero angles) — submitted through the same path.</summary>
        public bool ResetSide(SeatedHandSide side)
        {
            SetNextSide(side);
            var s = Side(side);
            s.FlexionExtDeg = 0;
            s.RadialUlnarDeg = 0;
            s.PronationSupDeg = 0;
            s.Mapper = null; // re-arm with a fresh neutral calibration
            return SubmitNext();
        }

        /// <summary>Saves the CURRENT side's angles into a named slot
        /// (the operator's pose memory; the accepted quaternion is NOT
        /// re-decoded — the degrees are the truth).</summary>
        public bool SavePose(SeatedHandSide side, out string slotId)
        {
            var s = Side(side);
            slotId = side + "-pose-" + _sequence;
            _saved[slotId] = (s.FlexionExtDeg, s.RadialUlnarDeg,
                s.PronationSupDeg);
            return true;
        }

        /// <summary>Restores a saved pose onto the CURRENT side and
        /// submits it through the authorized path. Unknown slots are
        /// refused.</summary>
        public bool RestorePose(SeatedHandSide side, string slotId)
        {
            if (string.IsNullOrEmpty(slotId) ||
                !_saved.TryGetValue(slotId, out var pose))
            {
                Side(side).LastRefusal = "unknown-slot";
                return false;
            }
            SetNextSide(side);
            SetAnatomicalAngles(pose.Item1, pose.Item2, pose.Item3);
            return SubmitNext();
        }

        readonly System.Collections.Generic.Dictionary<string,
            (double, double, double)> _saved =
            new System.Collections.Generic.Dictionary<string,
                (double, double, double)>();

        /// <summary>The target angles of the CURRENT side (degrees).</summary>
        public (double Fe, double Ru, double Ps) Targets(SeatedHandSide side)
        {
            var s = Side(side);
            return (s.FlexionExtDeg, s.RadialUlnarDeg, s.PronationSupDeg);
        }

        /// <summary>The ACTUAL accepted readback for a side (nullable —
        /// null before the first accepted submission).</summary>
        public AnatomicalWristPose? AcceptedReadback(SeatedHandSide side) =>
            Side(side).LastAccepted;

        /// <summary>
        /// r2 (review hour17): the ACTUAL wrist position the authorized
        /// chain accepted (nullable — null before the first accepted
        /// submission). Read from the Host snapshot, NOT from the command
        /// the lab sent, so target and actual are separate values.
        /// </summary>
        public Vector3? ActualPositionReadback(SeatedHandSide side) =>
            Side(side).LastActualPositionM;

        public string LastRefusal(SeatedHandSide side) =>
            Side(side).LastRefusal;

        /// <summary>The mapper's axis provenance for a side
        /// (bone-readback or software-reference).</summary>
        public string AxisProvenance(SeatedHandSide side)
        {
            var m = Side(side).Mapper;
            return m != null ? m.Provenance : axisProvenance;
        }

        /// <summary>
        /// r1: the scene REFRESHES ITS OWN display every frame from the
        /// readable status — a person watching the scene sees their input
        /// land immediately, no test pushes text anywhere.
        /// </summary>
        TextMesh _display;

        void Update()
        {
            if (_display == null)
            {
                var root = GameObject.Find(RootName);
                if (root == null) return;
                var t = root.transform.Find(DisplayRootName);
                if (t == null) return;
                _display = t.GetComponent<TextMesh>();
                if (_display == null) return;
                EnsureDisplayFacing(t);
            }
            RefreshAllReadbacks();
            _display.text = ReadableStatus();
        }

        /// <summary>
        /// r2: fills the pending readbacks from the AUTHORIZED SNAPSHOT as
        /// soon as the chain publishes the accepted frame. Until then the
        /// refusal string honestly says "readback-pending" - the lab never
        /// passes the outgoing command off as the chain's answer.
        /// </summary>
        public void MarkReadbackPending(SeatedHandSide side) =>
            Side(side).ReadbackPending = true;

        public void RefreshAllReadbacks()
        {
            RefreshReadback(SeatedHandSide.Left, Side(SeatedHandSide.Left));
            RefreshReadback(SeatedHandSide.Right, Side(SeatedHandSide.Right));
        }

        void RefreshReadback(SeatedHandSide side, SideState s)
        {
            if (!s.ReadbackPending) return;
            if (demo == null ||
                !demo.TryGetSnapshot(side, out var snap) ||
                !snap.Active || !snap.HasWrist)
                return; // stays pending; never fake the readback
            s.LastAccepted = s.Mapper.DecomposePose(snap.WristRotationXyzw);
            s.LastActualPositionM = snap.WristPositionM;
            s.ReadbackPending = false;
            s.LastRefusal = "none";
        }

        /// <summary>
        /// r1: one READABLE block per side — target, accepted readback,
        /// residual, axis provenance and source. The operator sees WHAT
        /// was accepted, not just what was requested.
        /// </summary>
        public string ReadableStatus()
        {
            var l = ReadableSide(SeatedHandSide.Left);
            var r = ReadableSide(SeatedHandSide.Right);
            return "anatomical wrist lab (MANUAL software command)\n" + l
                 + "\n" + r;
        }

        string ReadableSide(SeatedHandSide side)
        {
            var s = Side(side);
            var acc = s.LastAccepted;
            string accepted = acc != null
                ? string.Format("FE {0:F1} RU {1:F1} PS {2:F1} deg, residual {3:F4} rad",
                    acc.Value.FlexionExtensionRad * 180.0 / Math.PI,
                    acc.Value.RadialUlnarRad * 180.0 / Math.PI,
                    acc.Value.PronationSupinationRad * 180.0 / Math.PI,
                    acc.Value.ResidualRad)
                : "none yet";
            // r2 (review hour17): the ACTUAL position comes from the
            // authorized chain snapshot, shown SEPARATELY from the target
            var pos = s.LastActualPositionM;
            string actualPos = pos != null
                ? string.Format("({0:F3}, {1:F3}, {2:F3}) m",
                    pos.Value.x, pos.Value.y, pos.Value.z)
                : "none yet";
            return string.Format(
                "{0}: target FE {1:F1} RU {2:F1} PS {3:F1} deg | accepted: {4} " +
                "| actual pos: {5} | axes: {6} | refusal: {7}",
                side, s.FlexionExtDeg, s.RadialUlnarDeg, s.PronationSupDeg,
                accepted, actualPos, AxisProvenance(side), s.LastRefusal);
        }
    }
}
