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

        // r3 (review hour18): the rig-actual layer identities. The Elena
        // wrist bone is authored as hand.R_02 (glTFast appends a numeric
        // node id; ElenaNativeRigProfile.MatchesBone matches both).
        public const string LeftHandName = "ElenaHand_L";
        public const string RightHandName = "ElenaHand_R";
        public const string WristBoneSegment = "hand.R_02";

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
            // r3 (review hour18): every published layer carries its own
            // async stamp - a value without its epoch cannot be compared
            // honestly against a value sampled at another moment
            public long AcceptedFrame = -1;
            // r3: the routed revision the readback was LAST filled from —
            // a disconnected driver freezes the final lane, and re-reading
            // its stale wrist would echo an old answer as a new one
            public long FilledRoutedRevision = -1;
            // r3: the authorized-input lane's raw wrist quaternion at the
            // fill moment (the decomposed angles alone cannot be compared
            // against the rig bone's world rotation)
            public bool HasAcceptedRotation;
            public Quaternion LastAcceptedRotation = Quaternion.identity;
            public bool ReadbackPending;
            public string LastRefusal = "none";
            // r3 (review hour18): the THIRD layer - the Elena skeleton's
            // own wrist output, read from the instantiated bone Transform
            // (not from any lane echo: command nor authorized input)
            public Transform RigWrist;
            public string RigBoneName = "unresolved";
            public Vector3? LastRigWristPositionM;
            public Quaternion? LastRigWristRotation;
            public long RigSampleFrame = -1;
            public double RigInputErrorM = -1.0;   // <0 = not yet measurable
            public double RigInputErrorDeg = -1.0; // <0 = not yet measurable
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
                // r3: RefreshReadback's verdict is the single source of
                // truth — it fills only from a NEW routed publication and
                // reports "readback-pending" otherwise (disconnected rig
                // driver => frozen final lane => honest pending)
                RefreshReadback(_nextSide, s);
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

        /// <summary>
        /// r3 (review hour18): the Elena skeleton's OWN wrist output — the
        /// instantiated wrist bone's world position. This is neither the
        /// command nor the authorized input echo; it is what the rig
        /// actually rendered.
        /// </summary>
        public Vector3? RigWristPosition(SeatedHandSide side) =>
            Side(side).LastRigWristPositionM;

        /// <summary>r3: the rig wrist bone's world rotation at the last
        /// rig sample (the driver-connected tracking observable).</summary>
        public Quaternion? RigWristRotation(SeatedHandSide side) =>
            Side(side).LastRigWristRotation;

        /// <summary>r3: the matched wrist bone's instantiated name
        /// (honest provenance for the rig readback).</summary>
        public string RigWristBoneName(SeatedHandSide side) =>
            Side(side).RigBoneName;

        /// <summary>
        /// r3: |authorized-input wrist position − rig bone wrist position|
        /// in meters at the last sample, and the angular distance between
        /// the authorized-input rotation and the rig bone's world rotation
        /// in degrees. Both &lt;0 = not yet measurable (the review asks the
        /// error be MEASURED, not assumed zero — the two layers may sit on
        /// different reference points, so the value is reported as-is).
        /// </summary>
        public (double PosErrM, double RotErrDeg) RigInputError(
            SeatedHandSide side) =>
            (Side(side).RigInputErrorM, Side(side).RigInputErrorDeg);

        /// <summary>
        /// r3: the rig side of the write path — the HandRigDriver that
        /// owns the bone writes for a side (resolved from that side's
        /// Elena hand instance; null if absent). The disconnect
        /// counterexample disables exactly this, so the authorized input
        /// keeps updating while the skeleton cannot move.
        /// </summary>
        public HandRigDriver SideDriver(SeatedHandSide side)
        {
            var hand = HandRoot(side);
            if (hand == null) return null;
            var driver = hand.GetComponentInChildren<HandRigDriver>(true);
            return driver;
        }

        /// <summary>
        /// r3: resolves the wrist bone Transform under a side's hand
        /// instance (cached per side; re-resolves after any scene change
        /// that nulls it). Returns null while unresolved.
        /// </summary>
        public Transform ResolveRigWrist(SeatedHandSide side)
        {
            var s = Side(side);
            if (s.RigWrist != null) return s.RigWrist;
            var hand = HandRoot(side);
            if (hand == null) return null;
            foreach (var t in hand.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && ElenaNativeRigProfile.MatchesBone(
                        t.name, WristBoneSegment))
                {
                    s.RigWrist = t;
                    s.RigBoneName = t.name;
                    return t;
                }
            }
            return null;
        }

        Transform HandRoot(SeatedHandSide side)
        {
            var root = GameObject.Find(RootName);
            if (root == null) return null;
            return root.transform.Find(
                side == SeatedHandSide.Left ? LeftHandName : RightHandName);
        }

        public string LastRefusal(SeatedHandSide side) =>
            Side(side).LastRefusal;

        /// <summary>r3: honest view of the readback gate's internal state
        /// (pending flag + last filled routed revision) for tests and the
        /// curious operator — never a substitute for the layers themselves.</summary>
        /// <summary>r2 (H06-126 review v4): read-only view of the
        /// readback gate for the ROM lab's presentation reader — whether
        /// the gate has filled an accepted routed rotation.</summary>
        public bool HasAcceptedRotation(SeatedHandSide side) =>
            Side(side).HasAcceptedRotation;

        /// <summary>r2 (H06-126): the routed revision the current
        /// readback fill came from (the freshness key).</summary>
        public long ReadbackRoutedRevision(SeatedHandSide side) =>
            Side(side).FilledRoutedRevision;

        /// <summary>r2 (H06-126): the accepted rotation quaternion from
        /// the LAST routed publication the gate filled (calibrated local
        /// space — the wrist bone receives it verbatim).</summary>
        public Quaternion LastAcceptedRotation(SeatedHandSide side) =>
            Side(side).LastAcceptedRotation;

        public string ReadbackGateDiagnostics(SeatedHandSide side)
        {
            var s = Side(side);
            return string.Format("pending={0} filledRoutedRev={1}",
                s.ReadbackPending, s.FilledRoutedRevision);
        }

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
            // r3: the rig-actual layer is sampled EVERY frame (not only on
            // pending readbacks) — it is the skeleton's live output, and
            // each sample carries its own epoch (frame + realtime)
            SampleRigWrist(SeatedHandSide.Left, Side(SeatedHandSide.Left));
            SampleRigWrist(SeatedHandSide.Right, Side(SeatedHandSide.Right));
        }

        void RefreshReadback(SeatedHandSide side, SideState s)
        {
            if (!s.ReadbackPending) return;
            if (demo == null ||
                !demo.TryGetSnapshot(side, out var snap) ||
                !snap.Active || !snap.HasWrist)
            {
                // stays pending; never fake the readback. r3: say so —
                // a frozen/invalidated final lane (disconnected rig
                // driver) must not hide behind the previous fill's "none"
                s.LastRefusal = "readback-pending";
                return;
            }
            // r3 (review hour18): fill only from a NEW routed publication.
            // The authorized-input INGRESS keeps accepting (its revision
            // advances) even when the rig driver is disconnected, but the
            // final lane then freezes or is invalidated — reading it
            // would present the old pose as the fresh answer.
            if (snap.RoutedRevision == s.FilledRoutedRevision)
            {
                s.LastRefusal = "readback-pending";
                return;
            }
            s.FilledRoutedRevision = snap.RoutedRevision;
            s.LastAccepted = s.Mapper.DecomposePose(snap.WristRotationXyzw);
            s.LastActualPositionM = snap.WristPositionM;
            s.HasAcceptedRotation = true;
            s.LastAcceptedRotation = snap.WristRotationXyzw;
            s.ReadbackPending = false;
            s.LastRefusal = "none";
            s.AcceptedFrame = Time.frameCount; // r3: honest epoch for the fill
        }

        /// <summary>
        /// r3 (review hour18): reads the Elena skeleton's actual wrist
        /// output from the bone Transform and measures the error against
        /// the authorized-input layer. Sampling and measuring are two
        /// different moments — both keep their own stamps and are labeled
        /// as such in the status, never merged into one "actual".
        /// </summary>
        void SampleRigWrist(SeatedHandSide side, SideState s)
        {
            var wrist = ResolveRigWrist(side);
            if (wrist == null) return; // hand not in scene yet: stay honest
            s.LastRigWristPositionM = wrist.position;
            s.LastRigWristRotation = wrist.rotation;
            s.RigSampleFrame = Time.frameCount;
            // r3: measure the input-vs-rig error ONLY between same-lane
            // published values; if the auth layer has not published yet the
            // error stays "not yet measurable" (-1) — no fabricated zero
            if (s.LastActualPositionM != null && s.HasAcceptedRotation)
            {
                s.RigInputErrorM = Vector3.Distance(
                    s.LastActualPositionM.Value,
                    s.LastRigWristPositionM.Value);
                s.RigInputErrorDeg = Quaternion.Angle(
                    s.LastAcceptedRotation, s.LastRigWristRotation.Value);
            }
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
            // r3 (review hour18): THREE layers, each labeled as what it is.
            // "auth-input" is what the authorized chain accepted (with the
            // frame it was filled at); it is NOT the skeleton's output.
            var pos = s.LastActualPositionM;
            string authPos = pos != null
                ? string.Format("({0:F3}, {1:F3}, {2:F3}) m @f{3}",
                    pos.Value.x, pos.Value.y, pos.Value.z, s.AcceptedFrame)
                : "none yet";
            // r3: the rig-actual layer — the Elena bone's own output, with
            // its sample epoch and the measured input-vs-rig error
            string rig = s.LastRigWristPositionM != null
                ? string.Format("{0} ({1:F3}, {2:F3}, {3:F3}) m @f{4}",
                    s.RigBoneName,
                    s.LastRigWristPositionM.Value.x,
                    s.LastRigWristPositionM.Value.y,
                    s.LastRigWristPositionM.Value.z,
                    s.RigSampleFrame)
                : "unresolved";
            string err = s.RigInputErrorM >= 0
                ? string.Format("|auth-rig| {0:F3} m / {1:F1} deg",
                    s.RigInputErrorM, s.RigInputErrorDeg)
                : "not yet measurable";
            return string.Format(
                "{0}: cmd FE {1:F1} RU {2:F1} PS {3:F1} deg | " +
                "auth-input: {4}, pos {5} | rig-actual: {6}, {7} | " +
                "axes: {8} | refusal: {9}",
                side, s.FlexionExtDeg, s.RadialUlnarDeg, s.PronationSupDeg,
                accepted, authPos, rig, err,
                AxisProvenance(side), s.LastRefusal);
        }
    }
}
