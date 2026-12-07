// GLM-H17-131: active finger extension-release exercise. The lab scores a
// COMPLETE flexion→extension cycle on ONE operator-chosen finger using the
// ACTUAL Elena MCP/PIP/DIP bone readback from the accepted HandJointLab
// (ReadDrivenJoint). A release only scores after all three joints were
// genuinely FLEXED first: an initially-extended finger or a one-joint-only
// motion can never be mistaken for a completed release. Manual software
// geometry only — the readout is labelled software output, never a measured
// patient movement.
using System;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingerExtensionReleaseLab : MonoBehaviour
    {
        public enum Finger { Thumb = 0, Index = 1, Middle = 2, Ring = 3, Little = 4 }
        public enum TrialPhase { Idle, Flexing, Flexed, Released }

        public const float DefaultFlexedThresholdDeg = 30f;
        public const float DefaultReleaseThresholdDeg = 10f;

        [SerializeField] HandJointLab jointLab;
        [SerializeField] public float flexedThresholdDeg = DefaultFlexedThresholdDeg;
        [SerializeField] public float releaseThresholdDeg = DefaultReleaseThresholdDeg;
        [SerializeField] HandSide activeSide = HandSide.Right;

        Finger _target;
        TrialPhase _phase = TrialPhase.Idle;
        bool _scored;
        readonly float[] _maxFlexed = new float[3];   // MCP, PIP, DIP
        readonly float[] _minRelease = new float[3];  // MCP, PIP, DIP
        string _targetName = string.Empty;

        /// <summary>Wiring point for the builder and tests: the accepted
        /// HandJointLab whose ReadDrivenJoint is the actual bone read.</summary>
        public HandJointLab JointLab
        {
            get => jointLab;
            set => jointLab = value;
        }

        public HandSide ActiveSide => activeSide;
        public Finger Target => _target;
        public TrialPhase Phase => _phase;
        public bool Scored => _scored;
        public string TargetName => _targetName;

        /// <summary>Max observed angle per joint while Flexed
        /// (MCP, PIP, DIP) — the honest depth-of-flexion record.</summary>
        public float MaxFlexedDeg(int joint) =>
            joint >= 0 && joint < 3 ? _maxFlexed[joint] : -1f;

        /// <summary>Min observed angle per joint since Flexed
        /// (MCP, PIP, DIP) — the honest depth-of-extension record.</summary>
        public float MinReleaseDeg(int joint) =>
            joint >= 0 && joint < 3 ? _minRelease[joint] : -1f;

        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>r2 (review NO-RUNTIME-UI): live status screen wired by
        /// the builder. OperatorTick rewrites its text every frame with the
        /// phase, per-joint actual depths, refusal and provenance banner,
        /// so the SAVED scene is operable and readable without test code.</summary>
        [SerializeField] TextMesh statusScreen;

        /// <summary>TextMesh the live operator status is written to.</summary>
        public TextMesh StatusScreen
        {
            get => statusScreen;
            set => statusScreen = value;
        }

        static int ControlIndex(Finger finger, int joint)
        {
            // frozen 20-control contract: each finger owns four controls
            // (MCP, PIP, DIP, spread); the thumb chain starts at 0.
            return (int)finger * 4 + joint;
        }

        /// <summary>(Spec function: SelectSideAndTarget.) Arms one trial:
        /// the chosen finger on the chosen side must be FLEXED past the
        /// threshold on all three joints (MCP/PIP/DIP) before a release is
        /// meaningful. Invalid input is refused with a typed reason.</summary>
        public bool SelectSideAndTarget(HandSide side, Finger finger)
        {
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side";
                return false;
            }
            if (finger < Finger.Thumb || finger > Finger.Little)
            {
                LastRefusal = "invalid-finger-" + (int)finger;
                return false;
            }
            if (jointLab == null)
            {
                LastRefusal = "joint-lab-missing";
                return false;
            }
            activeSide = side;
            _target = finger;
            _targetName = finger + "-" + side;
            _phase = TrialPhase.Flexing;
            _scored = false;
            for (int j = 0; j < 3; j++)
            {
                _maxFlexed[j] = float.NegativeInfinity;
                _minRelease[j] = float.PositiveInfinity;
            }
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: SampleActualBones.) The ACTUAL angles
        /// (degrees from each joint's baseline) of the target finger's
        /// MCP/PIP/DIP. Returns false with a typed refusal when the bone
        /// read is unavailable (tracking loss, unwired side).</summary>
        public bool SampleActualBones(out float[] degreesFromBaseline)
        {
            degreesFromBaseline = new float[3];
            if (_phase == TrialPhase.Idle || jointLab == null)
            {
                LastRefusal = _phase == TrialPhase.Idle
                    ? "no-armed-trial" : "joint-lab-missing";
                return false;
            }
            for (int joint = 0; joint < 3; joint++)
            {
                int channel = -1;
                if (!HandJointLab.TryGetFlexionChannel(
                        ControlIndex(_target, joint), out channel) ||
                    channel < 0)
                {
                    LastRefusal = "not-a-flexion-channel-" +
                                  ControlIndex(_target, joint);
                    return false;
                }
                var reading = jointLab.ReadDrivenJoint(activeSide, channel);
                if (!reading.Valid)
                {
                    LastRefusal = "bone-read-unavailable-joint-" + joint;
                    return false;
                }
                degreesFromBaseline[joint] = reading.DeltaDeg;
            }
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: Evaluate.) One evaluation step over the
        /// actual bone angles. The trial advances Flexing → Flexed only
        /// when ALL THREE joints pass the flexed threshold, and
        /// Flexed → Released only when ALL THREE joints come back under
        /// the release threshold. One-joint-only motion never advances;
        /// nothing scores without the flexed start.</summary>
        public bool Evaluate()
        {
            if (_phase == TrialPhase.Idle || _scored)
                return _scored;
            if (!SampleActualBones(out var angles))
                return false;

            switch (_phase)
            {
                case TrialPhase.Flexing:
                    for (int j = 0; j < 3; j++)
                        _maxFlexed[j] = Mathf.Max(_maxFlexed[j], angles[j]);
                    if (angles[0] >= flexedThresholdDeg &&
                        angles[1] >= flexedThresholdDeg &&
                        angles[2] >= flexedThresholdDeg)
                    {
                        _phase = TrialPhase.Flexed;
                        for (int j = 0; j < 3; j++)
                            _minRelease[j] = angles[j];
                    }
                    break;

                case TrialPhase.Flexed:
                    for (int j = 0; j < 3; j++)
                    {
                        _maxFlexed[j] = Mathf.Max(_maxFlexed[j], angles[j]);
                        _minRelease[j] = Mathf.Min(_minRelease[j], angles[j]);
                    }
                    if (angles[0] <= releaseThresholdDeg &&
                        angles[1] <= releaseThresholdDeg &&
                        angles[2] <= releaseThresholdDeg)
                    {
                        _phase = TrialPhase.Released;
                        _scored = true;
                    }
                    break;
            }
            return _scored;
        }

        /// <summary>(Spec function: ExportTrace.) Machine-readable trial
        /// record: side, target, phase, per-joint flexion/release depths
        /// and the manual-provenance banner (software output is reported
        /// separately from any measured human movement).</summary>
        public string ExportTrace()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"side\": \"").Append(activeSide).Append('"');
            sb.Append(", \"target\": \"").Append(_target).Append('"');
            sb.Append(", \"phase\": \"").Append(_phase).Append('"');
            sb.Append(", \"scored\": ").Append(_scored ? "true" : "false");
            sb.Append(", \"maxFlexedDeg\": [");
            for (int j = 0; j < 3; j++)
            {
                if (j > 0) sb.Append(", ");
                sb.Append(float.IsNegativeInfinity(_maxFlexed[j])
                    ? "null" : _maxFlexed[j].ToString("0.#"));
            }
            sb.Append("], \"minReleaseDeg\": [");
            for (int j = 0; j < 3; j++)
            {
                if (j > 0) sb.Append(", ");
                sb.Append(float.IsPositiveInfinity(_minRelease[j])
                    ? "null" : _minRelease[j].ToString("0.#"));
            }
            sb.Append("], \"thresholdsDeg\": {\"flexed\": ")
                .Append(flexedThresholdDeg).Append(", \"release\": ")
                .Append(releaseThresholdDeg).Append('}');
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation\"")
                .Append(", \"patientMeasurement\": \"none — no human " +
                        "movement is measured or claimed\"}");
            return sb.ToString();
        }

        public void Reset()
        {
            _phase = TrialPhase.Idle;
            _scored = false;
            _targetName = string.Empty;
            LastRefusal = "none";
        }

        // ---- r2 (review NO-RUNTIME-UI): runtime operator path ----------

        /// <summary>Arms + starts ONE operator trial from the running
        /// scene (the runtime equivalent of SelectSideAndTarget followed
        /// by a first honest sample). Same typed refusals as the test
        /// entry points; the trial then advances itself via OperatorTick
        /// in Update — no test code needed to operate the saved scene.</summary>
        public bool OperatorSelect(HandSide side, Finger finger)
        {
            if (!SelectSideAndTarget(side, finger)) return false;
            // an honest first sample: refuse immediately when the bone
            // read is unavailable so the operator sees it live
            if (!SampleActualBones(out _)) return false;
            return true;
        }

        /// <summary>One runtime operator step: evaluates the armed trial
        /// from the ACTUAL bone readback and refreshes the live status
        /// screen. Called from Update every frame; idempotent when idle.</summary>
        public void OperatorTick()
        {
            if (_phase != TrialPhase.Idle && !_scored)
                Evaluate();
            RefreshStatusScreen();
        }

        void Update()
        {
#if ENABLE_INPUT_SYSTEM
            PollOperatorKeyboard();
#endif
            OperatorTick();
        }

        // ---- r3 (review NO-USER-SELECTION): task-owned input handler ----

        /// <summary>r3: operator key enum, decoupled from any input
        /// package so tests and hosts can drive the handler without an
        /// InputSystem reference.</summary>
        public enum OperatorKey
        {
            SelectLeft, SelectRight, ToggleSide,
            Finger1, Finger2, Finger3, Finger4, Finger5,
            Reset,
            /// <summary>r4: hold-to-flex — the operator's FLEX input. A
            /// key HOLD, not a press: the finger curls while held.</summary>
            FlexHold,
            /// <summary>r4: releasing the hold — the finger extends back.</summary>
            ReleaseHold
        }

        /// <summary>The task-owned operator key handler. The keyboard
        /// poller maps device keys onto this; tests drive it directly —
        /// the mapping logic itself is the tested handler. Shared
        /// Host/Router untouched: keys are consumed only here.</summary>
        public void HandleOperatorKey(OperatorKey key)
        {
            switch (key)
            {
                case OperatorKey.SelectLeft:
                    if (SelectSideAndTarget(HandSide.Left, _target) ||
                        _phase == TrialPhase.Idle)
                        OperatorStatusLine = "side: Left (re-armed)";
                    break;
                case OperatorKey.SelectRight:
                    if (SelectSideAndTarget(HandSide.Right, _target) ||
                        _phase == TrialPhase.Idle)
                        OperatorStatusLine = "side: Right (re-armed)";
                    break;
                case OperatorKey.ToggleSide:
                    {
                        var other = activeSide == HandSide.Left
                            ? HandSide.Right : HandSide.Left;
                        if (SelectSideAndTarget(other, _target) ||
                            _phase == TrialPhase.Idle)
                            OperatorStatusLine = "side toggled to " + other;
                        break;
                    }
                case OperatorKey.Finger1: SelectFingerFromKey(Finger.Thumb); break;
                case OperatorKey.Finger2: SelectFingerFromKey(Finger.Index); break;
                case OperatorKey.Finger3: SelectFingerFromKey(Finger.Middle); break;
                case OperatorKey.Finger4: SelectFingerFromKey(Finger.Ring); break;
                case OperatorKey.Finger5: SelectFingerFromKey(Finger.Little); break;
                case OperatorKey.Reset:
                    Reset();
                    OperatorStatusLine = "reset (idle)";
                    break;
                case OperatorKey.FlexHold:
                    OperatorDrive(true);
                    break;
                case OperatorKey.ReleaseHold:
                    OperatorDrive(false);
                    break;
            }
        }

        /// <summary>r4 (review NO-MOTION-INPUT): the operator's hold-to-
        /// flex / release DRIVE for the selected finger, through the SAME
        /// accepted manual HandJointLab.SetControl route every other
        /// consumer uses (no direct Transform writes, no second writer).
        /// While held, the finger's three controls ramp towards full
        /// flexion; released, they return to the baseline pose. The trial's
        /// Evaluate() then reads the ACTUAL bones like it always does —
        /// the drive only moves the manual controls, never the score.</summary>
        public void OperatorDrive(bool held)
        {
            if (jointLab == null || _phase == TrialPhase.Idle)
            {
                OperatorStatusLine = held
                    ? "refused: no armed trial (select a finger first)"
                    : string.Empty;
                return;
            }
            float value = held ? 1f : 0f;
            bool routed = false;
            // SetControl takes the CONTROL index directly (frozen 20-control
            // contract): finger*4 + joint. No flexion-channel remapping
            // here — TryGetFlexionChannel would convert the other way and
            // the r4 draft wrote the wrong finger's controls.
            for (int joint = 0; joint < 3; joint++)
                routed = jointLab.SetControl(
                    activeSide, ControlIndex(_target, joint), value) || routed;
            OperatorStatusLine = held
                ? "driving flex (hold SPACE)…"
                : "released — extend back to rest";
            if (!routed)
                OperatorStatusLine = "refused: joint lab not bound";
        }

        void SelectFingerFromKey(Finger finger)
        {
            if (SelectSideAndTarget(activeSide, finger))
                OperatorStatusLine = "finger: " + finger + " on " + activeSide;
            else if (LastRefusal == "joint-lab-missing" ||
                     LastRefusal == "joint-lab-unbound")
                OperatorStatusLine = "refused: " + LastRefusal;
        }

        /// <summary>r3: the last input-handler status line, surfaced on
        /// the live screen (distinct from the trial's typed refusals).</summary>
        public string OperatorStatusLine { get; private set; } =
            "keys: L/R side, Tab toggle, 1-5 finger, " +
            "HOLD SPACE flex, X reset";

#if ENABLE_INPUT_SYSTEM
        void PollOperatorKeyboard()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            if (kb.lKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.SelectLeft);
            if (kb.rKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.SelectRight);
            if (kb.tabKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.ToggleSide);
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Finger1);
            if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Finger2);
            if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Finger3);
            if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Finger4);
            if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Finger5);
            if (kb.xKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Reset);
            // r4: SPACE is the HOLD-to-flex drive — press-and-hold curls
            // the selected finger through the manual SetControl route,
            // releasing extends it back (a HOLD, not a press)
            if (kb.spaceKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.FlexHold);
            if (kb.spaceKey.wasReleasedThisFrame)
                HandleOperatorKey(OperatorKey.ReleaseHold);
        }
#endif

        /// <summary>Builds the live operator status: phase, side+target,
        /// per-joint honest depth record, typed refusal and the provenance
        /// banner labelling every number as virtual-hand software output.</summary>
        public string BuildStatusText()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("FingerExtensionReleaseLab\n");
            if (_phase == TrialPhase.Idle)
            {
                sb.Append("no armed trial\n");
                // r3: live ACTUAL readings are visible even when idle —
                // the operator sees the honest bone state before arming
                sb.Append(BuildLiveReadingsLine());
                sb.Append('\n');
            }
            else
            {
                sb.Append(_targetName).Append("  phase: ").Append(_phase)
                    .Append(_scored ? "  SCORED" : "").Append('\n');
                if (_phase == TrialPhase.Flexing || _phase == TrialPhase.Flexed)
                {
                    sb.Append("flex depth MCP/PIP/DIP deg: ");
                    for (int j = 0; j < 3; j++)
                        sb.Append(float.IsNegativeInfinity(_maxFlexed[j])
                            ? "-" : _maxFlexed[j].ToString("0.#")).Append(' ');
                    sb.Append('\n');
                }
                sb.Append("refusal: ").Append(LastRefusal).Append('\n');
            }
            sb.Append(OperatorStatusLine).Append('\n');
            sb.Append("MANUAL software - virtual-hand simulation\n")
              .Append("no human movement is measured");
            return sb.ToString();
        }

        /// <summary>r3: one line of live ACTUAL flexion readings for the
        /// target finger's MCP/PIP/DIP (or dashes when unreadable) — the
        /// honest bone state, visible before and during any trial.</summary>
        string BuildLiveReadingsLine()
        {
            if (jointLab == null) return "live readings: (no joint lab)";
            if (!jointLab.IsBound) return "live readings: (not bound)";
            var sb = new System.Text.StringBuilder("live actual deg: ");
            for (int joint = 0; joint < 3; joint++)
            {
                int channel;
                if (!HandJointLab.TryGetFlexionChannel(
                        ControlIndex(_target, joint), out channel))
                {
                    sb.Append("- ");
                    continue;
                }
                var reading = jointLab.ReadDrivenJoint(activeSide, channel);
                sb.Append(reading.Valid
                    ? reading.DeltaDeg.ToString("0.#") : "-").Append(' ');
            }
            return sb.ToString();
        }

        void RefreshStatusScreen()
        {
            if (statusScreen != null &&
                statusScreen.text != null)
            {
                string next = BuildStatusText();
                if (statusScreen.text != next)
                    statusScreen.text = next;
            }
        }
    }
}
