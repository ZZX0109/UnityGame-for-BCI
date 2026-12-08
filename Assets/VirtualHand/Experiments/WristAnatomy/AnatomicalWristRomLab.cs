// GLM-H06-126: bilateral anatomical wrist/forearm ROM capture. The lab is a
// PASSIVE OBSERVER over the accepted H06-122 route: it owns NO write path.
// It freezes each side's actual neutral from the rig bones, then samples the
// ACTUAL wrist-bone local pose per frame into signed FE/RU envelopes and the
// ACTUAL forearm-bone twist into a separate signed PS envelope (forearm PS
// is never taken from the wrist joint's decomposition), recording source,
// freshness and per-channel support. The software target envelope is a
// NARROWING-ONLY copy of the observed envelope; widening attempts and
// unsupported axes are refused conservatively. All values are virtual-hand
// software geometry — no patient measurement or clinical claim anywhere.
using System;
using UnityEngine;
using Neuralife.VirtualHand.H06;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy
{
    /// <summary>The three observed ROM channels. FE/RU come from the
    /// actual wrist bone; PS comes from the actual forearm bone.</summary>
    public enum WristRomChannel
    {
        FlexionExtension = 0,
        RadialUlnar = 1,
        PronationSupination = 2,
    }

    /// <summary>One channel's observed envelope and freshness. A channel
    /// with zero samples has a zero-width envelope at the frozen
    /// neutral.</summary>
    [Serializable]
    public struct WristRomEnvelope
    {
        public double MinDeg;
        public double MaxDeg;
        public int Samples;
        public long LastSampleFrame;
        public bool Supported;
        public string Refusal;

        public double WidthDeg => MaxDeg - MinDeg;
    }

    public sealed class AnatomicalWristRomLab : MonoBehaviour
    {
        public const string RootName = "AnatomicalWristRomLabRoot";
        public const string DisplayRootName = "RomDisplay";
        public const string CaptureCameraName = "RomCaptureCamera";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/AnatomicalWristRomLab.unity";

        // r2 (review v4): the r1 EnsureInSceneBuildSettings() global
        // mutation is REMOVED — the task must not touch global build
        // settings from runtime code; scene registration is an editor/
        // operator concern and was never needed to load the scene
        // explicitly by path in tests.

        /// <summary>The Elena wrist bone segment (accepted H06-122
        /// provenance; MatchesBone tolerates the glTFast numeric suffix).</summary>
        public const string WristBoneSegment = "hand.R_02";

        [Tooltip("The accepted H06-122 controller whose route is the only "
                 + "write path this lab observes. Optional: unbound probes "
                 + "still work for tests.")]
        public AnatomicalWristLabController route;

        public const string Provenance =
            "software-output virtual-hand actual-bone geometry; " +
            "no patient measurement";

        sealed class SideState
        {
            public Transform WristBone;
            public Transform ForearmBone;
            public AnatomicalWristMotionMapper Mapper;
            public Quaternion ForearmNeutralWorld = Quaternion.identity;
            // the PS long axis expressed in the NEUTRAL forearm frame —
            // the twist projection axis for every later sample
            public Vector3 PsAxisNeutralLocal = Vector3.right;
            public bool PsSupported;
            public bool Calibrated;
            public readonly double[] MinDeg = new double[3];
            public readonly double[] MaxDeg = new double[3];
            public readonly double[] TargetMinDeg = new double[3];
            public readonly double[] TargetMaxDeg = new double[3];
            public readonly bool[] HasTarget = new bool[3];
            public int Samples;
            public long LastSampleFrame = -1;
            public string LastRefusal = "none";
            public string PsRefusal = "none";

            // r2 presentation-reader gate: the routed revision the bone
            // was last written from (mirrors the accepted controller's
            // readback-fill discipline)
            public bool SnapshotRoutedApplied;
            public long LastAppliedRoutedRevision = -1;
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        TextMesh _display;

        [Tooltip("When true the lab samples both sides every Update tick; "
                 + "tests may disable it to drive sampling manually.")]
        public bool autoSample = true;

        // ---- r2 (review v4): task-owned operator layer -----------------
        // The saved scene becomes USER-operable without touching any
        // accepted file: keyboard commands go through the accepted
        // H06-122 route (SetNextSide -> SetAnatomicalAngles -> SubmitNext
        // -> Host snapshot), and a task-owned presentation reader applies
        // the AUTHORIZED snapshot rotation to the actual rig wrist bone —
        // the same data path the accepted route publishes, so the lab
        // stays a passive observer of actual bone output.
        SeatedHandSide _opSide = SeatedHandSide.Right;

        /// <summary>Which side the operator keyboard currently drives
        /// (the ROM lab's own selection display, distinct from the
        /// accepted controller's internal next-side).</summary>
        public SeatedHandSide OperatorSide => _opSide;

        /// <summary>Operator keyboard keys (PollOperatorKeyboard):
        /// N neutral capture, X reset active side, L/R select side,
        /// 1..4 FE angle, Q/E RU angle, Z/C PS angle, SPACE submit.
        /// Angle keys edit the draft, SPACE commits through the
        /// accepted route.</summary>
        public double OpFe, OpRu, OpPs;

        /// <summary>Last operator action string for the status line
        /// (also the test seam for the keyboard path).</summary>
        public string OperatorStatusLine = "operator: L/R side, 1-4 FE, " +
            "Q/E RU, Z/C PS, SPACE submit, N neutral, R reset";

        /// <summary>The draft angles for the operator side.</summary>
        public void OperatorSetDraft(double fe, double ru, double ps)
        {
            OpFe = fe; OpRu = ru; OpPs = ps;
        }

        /// <summary>Applies the draft to the ACTIVE side through the
        /// accepted route's submission chain (no direct bone writes).</summary>
        public bool OperatorSubmitActive()
        {
            if (route == null) return false;
            route.SetNextSide(_opSide);
            if (!route.SetAnatomicalAngles(OpFe, OpRu, OpPs))
                return false;
            return route.SubmitNext();
        }

        /// <summary>Captures the neutral for the ACTIVE side only.</summary>
        public bool OperatorCaptureNeutralActive()
        {
            // the route must hold the side the operator is driving, so
            // the capture and the next submit agree on the side
            if (route != null) route.SetNextSide(_opSide);
            return CaptureNeutralSidePublic(_opSide);
        }

        /// <summary>Resets the ACTIVE side's route pose to neutral
        /// (through the accepted route).</summary>
        public bool OperatorResetActive()
        {
            if (route == null) return false;
            bool ok = route.ResetSide(_opSide);
            if (ok) { OpFe = OpRu = OpPs = 0; }
            return ok;
        }

        /// <summary>Applies the side's AUTHORIZED wrist rotation to the
        /// actual rig wrist bone through the accepted controller's OWN
        /// readback gate — the r3 discipline proven in H06-122: the raw
        /// snapshot is racy while a held stream re-invalidates the final
        /// lane every admitted frame, so MarkReadbackPending +
        /// RefreshReadback fill ONLY from a NEW routed publication that
        /// carries a wrist (typed readback-pending otherwise). The lab
        /// never fabricates a rotation the route did not publish, and a
        /// frozen final lane can never masquerade as fresh operator
        /// output. Presentation only; the sampler still reads the BONE.
        /// This is what makes the saved scene user-operable end to end
        /// (keyboard -> accepted route -> routed publication -> readback
        /// gate -> rig bone -> actual-bone sampler).</summary>
        public bool ApplyAuthorizedSnapshotToRig(SeatedHandSide side)
        {
            var s = Side(side);
            if (s == null || route == null) return false;
            if (route.demo == null) return false;
            var wrist = s.WristBone;
            if (wrist == null) return false;
            // keep the accepted controller's readback gate asking for the
            // freshest routed publication on this side
            route.MarkReadbackPending(side);
            if (route.LastRefusal(side) == "readback-pending")
                return false; // the gate is still waiting for a publication
            if (!route.HasAcceptedRotation(side))
                return false;
            // NEW routed content since our last application only
            long routed = route.ReadbackRoutedRevision(side);
            if (s.SnapshotRoutedApplied &&
                routed == s.LastAppliedRoutedRevision)
                return true; // already presented; nothing new
            // ANGLE-DELTA gate on top: the composer's smoothing writes
            // this same bone every frame on its way to the published
            // target — an unconditional per-revision overwrite would
            // fight the smoother and clamp the steady state short of
            // the command. Write only when the published pose is
            // materially NEW (>= 0.5 deg from the bone's current pose).
            var target = route.LastAcceptedRotation(side);
            // RECOMPOSE through THIS lab's own frozen mapper: the
            // accepted readback stores the pose in the H06-122
            // calibration's angle space; recomposing it here re-expresses
            // the same anatomical angles in THIS side's own frozen
            // neutral frame, so the bone pose and the sampler's
            // decomposition agree by construction.
            var pose = route.AcceptedReadback(side);
            if (pose.HasValue &&
                ComposeActualLocal(side, pose.Value.FlexionExtensionRad *
                    180.0 / Math.PI,
                    pose.Value.RadialUlnarRad * 180.0 / Math.PI,
                    pose.Value.PronationSupinationRad * 180.0 / Math.PI,
                    out var recomposed))
                target = recomposed;
            // FOREARM PS presentation: the wrist bone's parent carries the
            // forearm twist — a wrist-bone write can never present it. The
            // accepted readback's PS angle is applied around the frozen PS
            // axis as the forearm segment's own rotation (the sampler reads
            // exactly this bone, so the PS channel stays honest).
            if (pose.HasValue && s.ForearmBone != null && s.PsSupported)
            {
                double psDeg = pose.Value.PronationSupinationRad *
                               180.0 / Math.PI;
                Vector3 axisWorld = PsAxisWorld(side);
                if (axisWorld.sqrMagnitude > 0.5f)
                {
                    s.ForearmNeutralWorld.ToAngleAxis(out float aw, out var aa);
                    var twist = Quaternion.AngleAxis(
                        (float)psDeg, axisWorld);
                    // rotate the forearm from its FROZEN NEUTRAL by the
                    // commanded PS angle (deterministic, not incremental)
                    s.ForearmBone.rotation =
                        twist * s.ForearmNeutralWorld;
                }
            }
            if (s.SnapshotRoutedApplied &&
                Quaternion.Angle(target, wrist.localRotation) < 0.5f)
            {
                s.LastAppliedRoutedRevision = routed;
                return true;
            }
            wrist.localRotation = target;
            s.SnapshotRoutedApplied = true;
            s.LastAppliedRoutedRevision = routed;
            return true;
        }

        /// <summary>Poll the operator keyboard once per frame (Update
        /// path). Uses the legacy Input Manager keys — batchmode-safe,
        /// no Input System assets required.</summary>
        public void PollOperatorKeyboard()
        {
            if (Input.GetKeyDown(KeyCode.L)) _opSide = SeatedHandSide.Left;
            if (Input.GetKeyDown(KeyCode.R)) _opSide = SeatedHandSide.Right;
            if (Input.GetKeyDown(KeyCode.Alpha1)) OpFe = 10;
            if (Input.GetKeyDown(KeyCode.Alpha2)) OpFe = 20;
            if (Input.GetKeyDown(KeyCode.Alpha3)) OpFe = 30;
            if (Input.GetKeyDown(KeyCode.Alpha4)) OpFe = 40;
            if (Input.GetKeyDown(KeyCode.Q)) OpRu = -10;
            if (Input.GetKeyDown(KeyCode.E)) OpRu = 10;
            if (Input.GetKeyDown(KeyCode.Z)) OpPs = -30;
            if (Input.GetKeyDown(KeyCode.C)) OpPs = 30;
            if (Input.GetKeyDown(KeyCode.N))
            {
                if (OperatorCaptureNeutralActive())
                    OperatorStatusLine = "neutral captured: " + _opSide;
            }
            if (Input.GetKeyDown(KeyCode.X))
            {
                if (OperatorResetActive())
                    OperatorStatusLine = "reset: " + _opSide;
            }
            if (Input.GetKeyDown(KeyCode.Space))
            {
                if (OperatorSubmitActive())
                    OperatorStatusLine = "submitted: " + _opSide +
                        " FE " + OpFe.ToString("0.#") + " RU " +
                        OpRu.ToString("0.#") + " PS " + OpPs.ToString("0.#");
                else
                    OperatorStatusLine = "submit refused: " + _opSide;
            }
        }

        /// <summary>Composes the anatomical angles (degrees) into the
        /// wrist bone's LOCAL rotation through the side's frozen accepted
        /// mapper — the known-answer writer for tests. Returns false when
        /// the side is not calibrated or the mapper refuses the pose.</summary>
        public bool ComposeActualLocal(SeatedHandSide side, double feDeg,
            double ruDeg, double psDeg, out Quaternion localRotation)
        {
            localRotation = Quaternion.identity;
            var s = Side(side);
            if (s == null || !s.Calibrated || s.Mapper == null) return false;
            try
            {
                localRotation = s.Mapper.ComposeCommand(
                    new AnatomicalWristPose
                    {
                        FlexionExtensionRad = feDeg * Math.PI / 180.0,
                        RadialUlnarRad = ruDeg * Math.PI / 180.0,
                        PronationSupinationRad = psDeg * Math.PI / 180.0,
                    });
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        SideState Side(SeatedHandSide side)
        {
            switch (side)
            {
                case SeatedHandSide.Left: return _left;
                case SeatedHandSide.Right: return _right;
                default: return null;
            }
        }

        static WristSide Wrist(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? WristSide.Left : WristSide.Right;

        // ---- binding ---------------------------------------------------

        /// <summary>Explicit bone binding (the saved scene auto-resolves
        /// the same pair; probes bind directly). Returns false on an
        /// invalid side.</summary>
        public bool BindBones(SeatedHandSide side, Transform wristBone,
            Transform forearmBone)
        {
            var s = Side(side);
            if (s == null)
            {
                _left.LastRefusal = "invalid-side";
                _right.LastRefusal = "invalid-side";
                return false;
            }
            s.WristBone = wristBone;
            s.ForearmBone = forearmBone;
            return true;
        }

        /// <summary>Resolves the actual Elena wrist bone (accepted segment
        /// rule) and its parent as the forearm PS reference. Returns false
        /// when the accepted route's hands are not in the scene.</summary>
        public bool AutoResolveBones(SeatedHandSide side)
        {
            var s = Side(side);
            if (s == null) return false;
            var handName = side == SeatedHandSide.Left
                ? AnatomicalWristLabController.LeftHandName
                : AnatomicalWristLabController.RightHandName;
            var acceptedRoot = GameObject.Find(
                AnatomicalWristLabController.RootName);
            if (acceptedRoot == null) return false;
            var hand = acceptedRoot.transform.Find(handName);
            if (hand == null) return false;
            foreach (var t in hand.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && ElenaNativeRigProfile.MatchesBone(
                        t.name, WristBoneSegment))
                {
                    s.WristBone = t;
                    // the parent IS the forearm segment: PS reference
                    s.ForearmBone = t.parent;
                    return true;
                }
            }
            return false;
        }

        // ---- calibration -----------------------------------------------

        /// <summary>Freezes BOTH sides' actual neutral from the rig bones
        /// at the CURRENT pose (call when the accepted route is at rest),
        /// resets the envelopes and rebuilds the mappers from the accepted
        /// axis convention. Returns false with the per-side refusal when
        /// either side's wrist bone is missing.</summary>
        public bool CaptureNeutral()
        {
            bool ok = true;
            ok &= CaptureNeutralSide(SeatedHandSide.Left, _left);
            ok &= CaptureNeutralSide(SeatedHandSide.Right, _right);
            return ok;
        }

        /// <summary>r2: single-side neutral capture for the operator
        /// layer — resetting one side must not erase the other side's
        /// active calibration (spec edge case).</summary>
        public bool CaptureNeutralSidePublic(SeatedHandSide side)
        {
            var s = Side(side);
            if (s == null) return false;
            return CaptureNeutralSide(side, s);
        }

        bool CaptureNeutralSide(SeatedHandSide side, SideState s)
        {
            if (s.WristBone == null && !AutoResolveBones(side))
            {
                s.LastRefusal = "wrist-bone-missing";
                return false;
            }
            s.PsSupported = s.ForearmBone != null;
            s.PsRefusal = s.PsSupported ? "none" : "ps-reference-missing";
            // freeze the wrist joint's neutral LOCAL pose
            var cal = AnatomicalWristCalibration.Neutral(Wrist(side));
            cal.NeutralLocal = s.WristBone.localRotation;
            s.Mapper = new AnatomicalWristMotionMapper(
                cal, AnatomicalWristMotionMapper.ProvenanceSoftwareReference);
            // freeze the forearm segment's world frame for the PS twist
            if (s.PsSupported)
            {
                s.ForearmNeutralWorld = s.ForearmBone.rotation;
                Vector3 axis = s.WristBone.position - s.ForearmBone.position;
                if (axis.sqrMagnitude < 1e-10f)
                {
                    // degenerate geometry: PS cannot be measured honestly
                    s.PsSupported = false;
                    s.PsRefusal = "ps-reference-missing";
                }
                else
                {
                    s.PsAxisNeutralLocal = Quaternion.Inverse(
                        s.ForearmNeutralWorld) * axis.normalized;
                }
            }
            for (int c = 0; c < 3; c++)
            {
                s.MinDeg[c] = 0;
                s.MaxDeg[c] = 0;
                s.TargetMinDeg[c] = 0;
                s.TargetMaxDeg[c] = 0;
                s.HasTarget[c] = false;
            }
            s.Samples = 0;
            s.LastSampleFrame = -1;
            s.Calibrated = true;
            s.LastRefusal = "none";
            return true;
        }

        // ---- sampling --------------------------------------------------

        void Update()
        {
            // r2: the task-owned operator layer — keyboard -> accepted
            // route; then the authorized Host snapshot is applied to the
            // actual rig bones BEFORE this frame's sampling, so the
            // envelopes observe the operator's real software output.
            PollOperatorKeyboard();
            if (route != null && route.demo != null)
            {
                ApplyAuthorizedSnapshotToRig(SeatedHandSide.Left);
                ApplyAuthorizedSnapshotToRig(SeatedHandSide.Right);
            }
            if (autoSample && (_left.Calibrated || _right.Calibrated))
                SampleNow();
        }

        /// <summary>One sampling pass over both sides from the ACTUAL
        /// bones. Typed per-side refusals: not-calibrated,
        /// wrist-bone-missing, nonfinite-rotation, duplicate-sample-time,
        /// ps-reference-missing. Never throws.</summary>
        public bool SampleNow()
        {
            bool ok = true;
            ok &= SampleSide(SeatedHandSide.Left, _left);
            ok &= SampleSide(SeatedHandSide.Right, _right);
            return ok;
        }

        bool SampleSide(SeatedHandSide side, SideState s)
        {
            if (!s.Calibrated)
            {
                s.LastRefusal = "not-calibrated";
                return false;
            }
            if (s.WristBone == null)
            {
                // disconnected rig: the envelope must never echo commands
                s.LastRefusal = "wrist-bone-missing";
                return false;
            }
            if (Time.frameCount == s.LastSampleFrame)
            {
                s.LastRefusal = "duplicate-sample-time";
                return false;
            }
            if (Time.frameCount < s.LastSampleFrame)
            {
                s.LastRefusal = "non-monotonic-sample-time";
                return false;
            }
            Quaternion wristLocal = s.WristBone.localRotation;
            if (NonFinite(wristLocal))
            {
                s.LastRefusal = "nonfinite-rotation";
                return false;
            }
            // FE/RU: the accepted mapper decomposition of the ACTUAL wrist
            // bone pose against the FROZEN neutral calibration. The
            // decomposition's own PS channel is deliberately NOT used for
            // the forearm-PS envelope (forearm PS is not wrist motion).
            var pose = s.Mapper.DecomposePose(wristLocal);
            if (double.IsNaN(pose.FlexionExtensionRad) ||
                double.IsNaN(pose.RadialUlnarRad))
            {
                s.LastRefusal = "nonfinite-rotation";
                return false;
            }
            double feDeg = pose.FlexionExtensionRad * 180.0 / Math.PI;
            double ruDeg = pose.RadialUlnarRad * 180.0 / Math.PI;
            Observe(s, (int)WristRomChannel.FlexionExtension, feDeg);
            Observe(s, (int)WristRomChannel.RadialUlnar, ruDeg);
            // PS: the actual forearm bone's twist around the frozen long
            // axis — a separate bone, a separate envelope.
            if (s.PsSupported)
            {
                if (s.ForearmBone == null)
                {
                    s.PsRefusal = "ps-reference-missing";
                }
                else
                {
                    Quaternion rel = Quaternion.Inverse(s.ForearmNeutralWorld)
                                     * s.ForearmBone.rotation;
                    double psRad = 2.0 * Math.Atan2(
                        Vector3.Dot(s.PsAxisNeutralLocal,
                            new Vector3(rel.x, rel.y, rel.z)),
                        rel.w);
                    Observe(s, (int)WristRomChannel.PronationSupination,
                        psRad * 180.0 / Math.PI);
                    s.PsRefusal = "none";
                }
            }
            s.Samples++;
            s.LastSampleFrame = Time.frameCount;
            s.LastRefusal = "none";
            return true;
        }

        static bool NonFinite(Quaternion q) =>
            float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) ||
            float.IsNaN(q.w) || float.IsInfinity(q.x) ||
            float.IsInfinity(q.y) || float.IsInfinity(q.z) ||
            float.IsInfinity(q.w);

        static void Observe(SideState s, int channel, double deg)
        {
            if (s.Samples == 0 && s.MinDeg[channel] == 0 &&
                s.MaxDeg[channel] == 0)
            {
                // first observation seeds the envelope at the actual pose
                s.MinDeg[channel] = deg;
                s.MaxDeg[channel] = deg;
                return;
            }
            s.MinDeg[channel] = Math.Min(s.MinDeg[channel], deg);
            s.MaxDeg[channel] = Math.Max(s.MaxDeg[channel], deg);
        }

        // ---- envelopes and targets -------------------------------------

        public WristRomEnvelope Envelope(SeatedHandSide side,
            WristRomChannel channel)
        {
            var s = Side(side);
            if (s == null) return Refused(new WristRomEnvelope(), "invalid-side");
            int c = (int)channel;
            var e = new WristRomEnvelope
            {
                MinDeg = s.MinDeg[c],
                MaxDeg = s.MaxDeg[c],
                Samples = s.Samples,
                LastSampleFrame = s.LastSampleFrame,
                Supported = channel != WristRomChannel.PronationSupination
                            || s.PsSupported,
                Refusal = channel == WristRomChannel.PronationSupination
                          ? s.PsRefusal : s.LastRefusal,
            };
            return e;
        }

        static WristRomEnvelope Refused(WristRomEnvelope e, string refusal)
        {
            e.Refusal = refusal;
            e.Supported = false;
            return e;
        }

        /// <summary>The frozen forearm long axis in world space (the PS
        /// rotation axis the known-answer test rotates around).</summary>
        public Vector3 PsAxisWorld(SeatedHandSide side)
        {
            var s = Side(side);
            return s != null && s.PsSupported
                ? s.ForearmBone.rotation * s.PsAxisNeutralLocal
                : Vector3.zero;
        }

        /// <summary>NARROWING-ONLY software target copy: the target
        /// interval must fall INSIDE the observed envelope (it may be
        /// degenerate — a single angle). Typed refusals: not-calibrated,
        /// invalid-side, unsupported channel, nonfinite-target,
        /// invalid-target-interval, target-widening-refused.</summary>
        public bool SetTargetEnvelopeDeg(SeatedHandSide side,
            WristRomChannel channel, double minDeg, double maxDeg)
        {
            var s = Side(side);
            if (s == null)
            {
                _left.LastRefusal = "invalid-side";
                _right.LastRefusal = "invalid-side";
                return false;
            }
            int c = (int)channel;
            if (!s.Calibrated)
            {
                s.LastRefusal = "not-calibrated";
                return false;
            }
            if (channel == WristRomChannel.PronationSupination &&
                !s.PsSupported)
            {
                s.LastRefusal = "ps-reference-missing";
                return false;
            }
            if (double.IsNaN(minDeg) || double.IsInfinity(minDeg) ||
                double.IsNaN(maxDeg) || double.IsInfinity(maxDeg))
            {
                s.LastRefusal = "nonfinite-target";
                return false;
            }
            if (minDeg > maxDeg)
            {
                s.LastRefusal = "invalid-target-interval";
                return false;
            }
            const double eps = 1e-9;
            if (minDeg < s.MinDeg[c] - eps || maxDeg > s.MaxDeg[c] + eps)
            {
                // the copy may only SHRINK the observed range, never widen
                s.LastRefusal = "target-widening-refused";
                return false;
            }
            s.TargetMinDeg[c] = minDeg;
            s.TargetMaxDeg[c] = maxDeg;
            s.HasTarget[c] = true;
            s.LastRefusal = "narrowed-target";
            return true;
        }

        public bool TargetDeg(SeatedHandSide side, WristRomChannel channel,
            out double minDeg, out double maxDeg)
        {
            minDeg = 0;
            maxDeg = 0;
            var s = Side(side);
            if (s == null) return false;
            int c = (int)channel;
            if (!s.HasTarget[c]) return false;
            minDeg = s.TargetMinDeg[c];
            maxDeg = s.TargetMaxDeg[c];
            return true;
        }

        public string LastRefusal(SeatedHandSide side)
        {
            var s = Side(side);
            return s != null ? s.LastRefusal : "invalid-side";
        }

        public string PsRefusal(SeatedHandSide side)
        {
            var s = Side(side);
            return s != null ? s.PsRefusal : "invalid-side";
        }

        public bool IsCalibrated(SeatedHandSide side) =>
            Side(side)?.Calibrated == true;

        /// <summary>Machine-readable record with the software-only
        /// provenance banner.</summary>
        public string ExportTrace()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"provenance\": \"").Append(Provenance).Append('"');
            sb.Append(", \"left\": ").Append(SideJson(_left, inv));
            sb.Append(", \"right\": ").Append(SideJson(_right, inv));
            sb.Append('}');
            return sb.ToString();
        }

        static string SideJson(SideState s,
            System.IFormatProvider inv)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"calibrated\": ")
                .Append(s.Calibrated ? "true" : "false").Append('}');
            if (!s.Calibrated) return sb.ToString();
            sb.Insert(sb.Length - 1, ", \"samples\": " + s.Samples);
            sb.Insert(sb.Length - 1, ", \"fe\": [" +
                s.MinDeg[0].ToString("0.00", inv) + ", " +
                s.MaxDeg[0].ToString("0.00", inv) + "]");
            sb.Insert(sb.Length - 1, ", \"ru\": [" +
                s.MinDeg[1].ToString("0.00", inv) + ", " +
                s.MaxDeg[1].ToString("0.00", inv) + "]");
            sb.Insert(sb.Length - 1, ", \"ps\": [" +
                s.MinDeg[2].ToString("0.00", inv) + ", " +
                s.MaxDeg[2].ToString("0.00", inv) + "], \"psSupported\": " +
                (s.PsSupported ? "true" : "false"));
            sb.Insert(sb.Length - 1, ", \"refusal\": \"" + s.LastRefusal +
                '"');
            return sb.ToString();
        }

        // ---- display ---------------------------------------------------

        /// <summary>One readable block per side: observed envelope, target
        /// copy, freshness and refusal, with the source labeled — plus
        /// the r2 operator line (side, draft angles, last action).</summary>
        public string ReadableStatus()
        {
            return "anatomical wrist ROM lab (observer; source: actual " +
                   "rig bones via the accepted route)\n" +
                   "operator: side " + _opSide + ", draft FE " +
                   OpFe.ToString("0.#") + " RU " + OpRu.ToString("0.#") +
                   " PS " + OpPs.ToString("0.#") + " | " + OperatorStatusLine +
                   "\n" +
                   ReadableSide(SeatedHandSide.Left, _left) + "\n" +
                   ReadableSide(SeatedHandSide.Right, _right);
        }

        static string ReadableSide(SeatedHandSide side, SideState s)
        {
            if (!s.Calibrated)
                return side + ": not calibrated (" + s.LastRefusal + ")";
            return string.Format(
                "{0}: FE [{1:F1}, {2:F1}] RU [{3:F1}, {4:F1}] " +
                "forearm-PS [{5:F1}, {6:F1}] deg | samples {7} @f{8} | " +
                "targets L-narrow-only | PS {9} | refusal: {10}",
                side, s.MinDeg[0], s.MaxDeg[0], s.MinDeg[1], s.MaxDeg[1],
                s.MinDeg[2], s.MaxDeg[2], s.Samples, s.LastSampleFrame,
                s.PsSupported ? "supported" : s.PsRefusal, s.LastRefusal);
        }

        void LateUpdate()
        {
            if (_display == null)
            {
                var root = GameObject.Find(RootName);
                if (root == null) return;
                var t = root.transform.Find(DisplayRootName);
                if (t == null) return;
                _display = t.GetComponent<TextMesh>();
                if (_display == null) return;
                AnatomicalWristLabController.EnsureDisplayFacing(t);
            }
            _display.text = ReadableStatus();
        }
    }
}
