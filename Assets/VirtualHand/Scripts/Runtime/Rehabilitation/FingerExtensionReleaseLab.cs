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
    }
}
